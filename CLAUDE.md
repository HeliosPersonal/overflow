# Overflow

Private, ChatGPT-like LLM chat (Ollama-backed) plus Planning Poker, intentionally over-engineered as .NET microservices + a Next.js webapp. It was a Stack Overflow–style Q&A platform until the chat rework removed it (see `docs/superpowers/specs/2026-12-09-chat-rework-design.md`).

## Architecture

`webapp` → YARP gateway (`:8001` local, NGINX in k8s) → services:

| Route | Service | Storage / notes |
|---|---|---|
| `/chats/*` | ChatService | EF Core + Postgres, Wolverine durable outbox, Redis (rate limits, generation lock), Microsoft.Extensions.AI → Ollama; SSE streaming; **full accounts only** (anonymous-email guests get 403); `web_search` tool (SearXNG) via a function-invocation loop; SSE adds tool_start/tool_end; model catalog in a database SHARED by staging and production (admin page `/admin/models`, Ollama pull/delete from the admin panel) |
| `/profiles/*` | ProfileService | EF Core + Postgres; **source of truth for displayName + avatar** |
| `/stats/*` | StatsService | Marten event-sourcing (chat usage statistics); `/stats/chat/public` anonymous, `/stats/me` authenticated, `/stats/admin/*` admin role |
| `/estimation/*` | EstimationService | EF Core + Postgres + Redis + WebSockets; **no Wolverine/RabbitMQ** |
| `/notifications/*` | NotificationService | RabbitMQ + FluentEmail.Mailgun (password reset, verify email, welcome) |

Inter-service messaging: RabbitMQ via **Wolverine**. Contracts are plain `record` types in `Overflow.Contracts` (`ChatTopicCreated`, `ChatTopicDeleted`, `ChatMessageCompleted`, `ChatMessageRated`, `UserDeleted`, `SendNotification`, `AdminUserUpdated`). Shared libs: `Overflow.Common` (secrets, auth, Wolverine/RabbitMQ, migrations), `Overflow.ServiceDefaults` (OTel, health, discovery).

## Local dev

```bash
cd Overflow.AppHost && dotnet run   # all backend (Postgres, RabbitMQ, Redis, Ollama, Keycloak, YARP)
cd webapp && npm install && npm run dev   # frontend
```
Aspire dashboard `:18888`, app `:3000`. `webapp/.env.development` is committed and works out of the box — don't edit it for normal dev.
Models are managed in the admin page (`/admin/models`). On a fresh local database the catalog is seeded once from `ChatModelsSeed` in `appsettings` (default `qwen3.5:4b`, plus `qwen3:8b` in Development). Pull model weights from the admin page instead of `docker exec ... ollama pull`.
AppHost starts an `ollama` container but does not pull models; the admin page's "pull" action does that. AppHost also starts a `searxng` container (`:8080`) for web search, which needs a tool-capable model (`qwen3:8b` in Development) pulled from the admin page. Staging/production add tool-calling models from the admin page too ("Supports tool calling"), so they no longer need appsettings entries.

## Hard rules

- Package versions live in `Directory.Packages.props` only — never put `Version=` in a `.csproj`.
- Never hardcode hex colors in the webapp — use semantic tokens (see Styling). `npm run lint:design` (CI) enforces the surface and border rules.
- Chat message content (user and assistant) is **Markdown, not HTML**: render it with `react-markdown` **without** `rehype-raw`, never via `dangerouslySetInnerHTML`. If user-authored HTML is ever reintroduced it must be sanitized server-side (`HtmlSanitizer`) before persisting.
- Don't modify `webapp/.env.development`.

## Backend (services + CQRS)

- Every `Program.cs` starts with `AddEnvVariablesAndConfigureSecrets()` + `AddServiceDefaults()`, and every service also calls `ConfigureKeycloakFromSettings()` + `AddKeyCloakAuthentication()` (Chat, Profile, Stats, Estimation, Notification).
- **Authorization is per endpoint, not global.** There is no default-deny fallback policy: an action without `[Authorize]` is public. Public today: `GET /profiles`, `GET /profiles/{id}`, `GET /estimation/decks`, and `GET /stats/chat/public` (explicit `[AllowAnonymous]`). Every new endpoint that needs a user must carry `[Authorize]` (or a policy). ChatService controllers use the `ChatPolicies.FullAccount` policy (authenticated and not an anonymous-email guest).
- **CQRS via [CommandFlow](https://www.nuget.org/packages/CommandFlow)**: register with `AddCommandFlow(typeof(Program).Assembly)`. Handlers in `Features/<Entity>/Commands/` and `Features/<Entity>/Queries/`; commands/queries are `record`s implementing `ICommand<T>`/`IQuery<T>`. Controllers only delegate to `ISender`. Business failures use `CSharpFunctionalExtensions.Result<T>` (no exceptions).
- **ChatService**: topics and messages in `Features/Topics` and `Features/Messages`. Streaming lives in `Features/Messages/Generation/GenerationRunner` (SSE via `Http/SseResults`); it persists and publishes `ChatMessageCompleted` through `WolverineTransactionalPublisher` (durable outbox, `UseDurableOutboxOnAllSendingEndpoints`) in one transaction. `Llm/` holds the model registry (`ChatModelsSeed` / `ChatProviders` config; Ollama runs with `Think=false`), context trimming and the title prompt. The model catalog lives in `ModelsDbContext` (database `shared_chat_models`, tables `chat_models` and `model_pulls`); `IModelRegistry` serves an in-memory snapshot refreshed every 30 s, and admin endpoints are under `/chats/admin/*` (role `admin`). Model ids contain `/` and `:`, so they travel in request bodies or query strings, never in route segments. One active generation per user (Redis lock) plus per-minute and per-day message quotas. Web search state lives in `Llm/Search/SearchSession` (per-request, numbers sources globally; sources persisted on the message); quota is `Search:DailyLimit` per user per day (Redis). After each search the top `Search:PageReadCount` results (default 2) are fetched by `HttpPageReader` (SSRF-guarded by `PublicOnlyConnect`: public IPs only, also on redirects; text extracted by `HtmlText`, `Search:PageChars` per page, `Search:PageTimeoutSeconds` budget) and appended to the tool output as "Page excerpt" so the model has real content, not just meta descriptions; best effort, `PageReadCount: 0` disables.
- **Wolverine** uses `UseConventionalRouting()`: `bus.PublishAsync(...)` auto-routes, no registration. Listener queues are named `{MessageFullName}.{ApplicationName}`. Handlers (any class with `Handle`/`HandleAsync`) live in `<Service>/MessageHandlers/` and are auto-discovered.
- Pagination: `PaginationResult<T>`/`PaginationRequest` from `Overflow.Common`; page size defaults to 5 and is capped at 50. ChatService topic lists use cursor pagination.
- **Adding a service**: wire the two `Program.cs` calls above, register it in `Overflow.AppHost/AppHost.cs` (`.WithReference(...)` + YARP route), reference the 3 shared libs, and add the k8s base dir, overlay entries, ingress rule and CI image-matrix entry.
- **EF migrations**: `dotnet ef migrations add <Name> --project Overflow.<Service> --context <Service>DbContext` (from repo root). They auto-run at startup via `app.MigrateDbContextAsync<...>()`. The second ChatService context: `dotnet ef migrations add <Name> --project Overflow.ChatService --context ModelsDbContext --output-dir Data/ModelsMigrations`. **Migrations of the shared `ModelsDbContext` must be additive only** (add columns/tables; never drop, rename or narrow), because staging may run a newer schema than production.
- **Time zones**: the user's zone is `UserProfile.TimeZone` (IANA id, null = automatic = browser zone). Stats documents are bucketed in **15-minute UTC slots** (`Date` + `Slot`, see `ChatStatsIds`), and every `/stats/*` endpoint takes `?tz=<IANA>` (invalid = 400) and regroups slots into the viewer's calendar days (`LocalWindow`). Never bucket or compare days in UTC in new stats code. `ChatStatsSlotMigration` rebuilds the projection once from the event stream.
- **Event flows + admin panel**: admin delete endpoints in ProfileService publish `UserDeleted` to RabbitMQ (fire-and-forget); the `UserDeletedHandler`s in ProfileService, ChatService and StatsService do the cleanup. See `Overflow.Contracts/` and each service's `MessageHandlers/`.

## Webapp (Next.js 16, App Router)

React 19, TypeScript, Tailwind 4, HeroUI, react-hook-form + zod, zustand, react-markdown (+ rehype-highlight, remark-gfm), Recharts, next-auth v5, Vitest.

- **Server Actions** (`src/lib/actions/`, one file per domain: chat, stats, profile, admin, estimation, auth) are the primary data layer. All backend calls go through **`fetchClient<T>()`**: it prepends `API_URL`, attaches the session JWT, returns `{data, error}` (never throws), and calls `notFound()` on 404.
- **Chat** (`src/app/(main)/chat/**`, `src/components/chat/`, `src/lib/chat/`): token streaming is SSE proxied by the route handlers `src/app/api/chat/[topicId]/stream` and `src/app/api/chat/[topicId]/regenerate/[userMessageId]`, which attach the session JWT and forward the abort signal. Client state is `useChatStream` plus the zustand `useChatStore`. Request and SSE event schemas are in `src/lib/schemas/chat.ts`. Chat statistics: `stats-actions.ts` + `src/lib/schemas/chat-stats.ts`; the profile page shows personal stats, `/admin/stats` the admin dashboard.
- **Time zone**: effective zone = `tz-pref` cookie (saved profile preference) ?? `tz` cookie (browser, written by `TimeZoneProvider`) ?? UTC; read server-side with `getEffectiveZone()` (`src/lib/time/server.ts`), client-side with `useTimeZone()`. All date display/grouping goes through `src/lib/time/zone.ts` — don't use `toISOString().slice(0,10)`, `toLocaleDateString()` or `startOfDay` for user-facing days. The control lives on the own-profile page (`TimeZoneSettings`).
- **Right sidebar**: the "Popular models this week" widget is shown on profile pages only (`showRightSidebar` in `src/lib/layout.ts`).
- Zod schemas in `src/lib/schemas/` (form validation + `z.infer` types). Zustand stores and hooks in `src/lib/hooks/`. WebSocket (planning poker) is read-only push via `useRoomWebSocket.ts`; mutations go through server actions.
- Route groups: `(auth)` = bare layout, `(main)` = `LayoutShell`. `proxy.ts` redirects unauthed users off protected routes (`/chat*`, `/admin/*`, `/session`) to `/auth-gate`. Guests (anonymous accounts) on `/chat*` are redirected to their profile page to upgrade. `next.config.ts` 301-redirects the removed `/questions/*` URLs to `/chat`.
- **Styling**: HeroUI v3 (+ local wrappers in `src/components/ui/`, notably `Surface` / `surfaceClasses()`) + Tailwind 4 token classes (`bg-accent`, `text-foreground`, …). Color tokens in `src/lib/theme/colors.ts` (generated to CSS vars by `src/lib/theme/css.ts`); dark/light via `next-themes`. Full guide in `webapp/STYLE.md`.

## Auth (Keycloak, `overflow` realm)

- Services validate Keycloak JWTs (`KeycloakOptions` in `appsettings.json`); user id via `User.FindFirstValue(ClaimTypes.NameIdentifier)`. Webapp uses NextAuth (`src/auth.ts`): Keycloak SSO + Credentials providers.
- **Guests get real Keycloak accounts** (random creds, `anon_*@anonymous.overflow.local` email) so the backend has a single auth path. They can use Planning Poker; chat is for full accounts only. Flow: `createGuestAndSignIn()` → `POST /api/auth/anonymous` → sign in. Upgrade via `POST /api/auth/upgrade`. Helpers in `src/lib/keycloak-admin.ts` (`isAnonymousEmail`, `ANONYMOUS_EMAIL_DOMAIN`).
- Anonymous-user gotcha: Keycloak users need `emailVerified: true`, `requiredActions: []`, non-empty `lastName`, no custom attributes — else Direct Access Grant fails with "Account is not fully set up".

## Infra / CI / deploy

- Branches: `development` → staging (`apps-staging`), `main` → production (`apps-production`).
- CI (`.github/workflows/ci-cd.yml`): `build-and-test` (`dotnet build` + `dotnet test`, webapp `npm test`, `lint:design`) → `build-images` (GHCR) → `terraform` → `deploy-staging` / `deploy-production` (`kubectl apply -k k8s/overlays/<env>`, rollout checks, smoke tests). Manifests: `k8s/base/` (per service) + `k8s/overlays/{staging,production}/` (Kustomize).
- **`kubectl apply` does not prune**: removing a service also means deleting its Deployment, Service and Ingress by hand (`kubectl delete deployment,service,ingress <name> -n <ns>`).
- Chat streaming needs the NGINX ingress for `/api/chats` to keep `proxy-buffering: "off"` and `proxy-read-timeout` / `proxy-send-timeout` at 330s (set in both overlays on `chat-svc-ingress`).
- Chat in staging and production calls the shared Ollama in `infra-production` (`ChatProviders:Ollama:Url` in `appsettings.Staging.json` / `appsettings.Production.json`).
- **Secrets**: dev = appsettings + env vars only. Staging/prod = Infisical at startup (`AddEnvVariablesAndConfigureSecrets()`), keys in `SCREAMING_SNAKE_CASE` with `__` → `:` (e.g. `CONNECTION_STRINGS__CHAT_DB`). Databases are created by Terraform (`terraform/`); Terraform never drops them. The shared model catalog database `shared_chat_models` is also created by Terraform and is referenced from both environments. Its address comes from the Terraform-managed ConfigMap `overflow-infra-config` under the key `ConnectionStrings__modelsDb` (not from Infisical). That exact spelling is required: ConfigMap env vars use the plain env-var provider, so it maps to `ConnectionStrings:modelsDb`, which is what `GetConnectionString("modelsDb")` reads. Infisical `CONNECTION_STRINGS__MODELS_DB` may override it (the Infisical path converts keys via `Overflow.Common` `InfisicalSecretKeys.ToConfigurationKey`).
