# Chat Rework — Design Spec

**Date:** 2026-12-09
**Status:** Approved in brainstorming, pending spec review
**Summary:** Replace the Stack Overflow–style Q&A with a private, ChatGPT-like chat: per-user topics in a left sidebar (pinnable, searchable), a chat window with a model selector, token streaming, and chat-centric statistics. Also fix the light-theme surface system across all pages.

---

## 1. Decisions

| # | Topic | Decision |
|---|---|---|
| D1 | Fate of Q&A | **Full replacement.** Q&A, votes, tags, reputation, search are removed. |
| D2 | Model providers | `Microsoft.Extensions.AI` (`IChatClient`) abstraction + config-driven model registry. Only **Ollama** at launch; cloud providers pluggable later. |
| D3 | Streaming transport | **SSE**, proxied by a Next.js route handler that attaches the session JWT. |
| D4 | Service topology | New **`Overflow.ChatService`**; Question/Vote/Search/DataSeeder services deleted. |
| D5 | Statistics | Personal (profile), admin dashboard, public aggregates, 👍/👎 feedback — all four. |
| D6 | Access | **Full accounts only.** Guests (`anon_*`) are redirected to upgrade. Guest accounts remain for planning poker. |
| D7 | MVP features | Create/rename/delete topic, pin, model selector, markdown + code highlighting, Stop, **auto-title**, **regenerate + switch model mid-topic**, **search across topics**. Per-topic system prompt is out of scope. |
| D8 | Existing data | **Dropped without backup** (questionDb, voteDb, reputation, Marten Q&A streams). DataSeederService deleted. |
| D9 | Routing | `/chat`, `/chat/[topicId]`; gateway `/chats/*`; `/questions*` → **301** `/chat`. |
| D10 | Generation approach | **A: stream within the request.** Persist + publish via outbox on completion. Generation logic isolated so a background/resumable mode (Redis Streams) can be added later. |
| D11 | Light-theme surfaces | **Grey canvas, white cards** — mirror the dark-theme ladder; no borders between tonal levels. |

## 2. System Map

### Removed
- Projects: `Overflow.QuestionService`, `Overflow.VoteService`, `Overflow.SearchService`, `Overflow.DataSeederService` — plus their Dockerfiles, `k8s/base/*` dirs, overlay entries, CI jobs, AppHost registrations.
- YARP routes `/questions`, `/tags`, `/search`, `/votes`.
- Typesense (AppHost container, API key config/secrets, terraform vars), databases `questionDb`, `voteDb`.
- Contracts: `QuestionCreated`, `QuestionUpdated`, `QuestionDeleted`, `AnswerAccepted`, `AnswerCountUpdated`, `VoteCasted`, `VoteTargetType`, `UserReputationChanged`, `ReputationReason`, `Helpers/ReputationHelper`.
- ProfileService: reputation field, `UserReputationChangedHandler`, top-users sort.
- StatsService: `TrendingTagsProjection`, `TopUsersProjection`, `TagDailyUsage`, `UserDailyReputation`, related handlers/queries/endpoints.
- Webapp: `app/(main)/questions/*`, `app/(main)/admin/tags/*`, `lib/actions/question-actions.ts`, `lib/actions/tag-actions.ts`, TrendingTags/TopUsers widgets, `fetchProfileMap` if it has no remaining callers.
- NotificationService: answer/question-related templates, if any.

### Added
- `Overflow.ChatService` (route `/chats/*`): EF Core + Postgres `chatDb`, Wolverine + durable outbox, Redis (rate limits), `Microsoft.Extensions.AI` + OllamaSharp `IChatClient`.
- Contracts: `ChatTopicCreated`, `ChatTopicDeleted`, `ChatMessageCompleted`, `ChatMessageRated`.
- Webapp: `/chat`, `/chat/[topicId]`, SSE proxy `app/api/chat/[topicId]/stream/route.ts` (+ regenerate variant), `lib/actions/chat-actions.ts`, `lib/schemas/chat.ts`, `lib/hooks/useChatStream.ts`, `lib/hooks/useChatStore.ts`, `/admin/stats`, `components/ui/Surface.tsx`.

### Changed
- StatsService: new chat projections; gains Keycloak auth (anonymous public endpoints remain).
- ProfileService: no reputation; profile page shows personal chat stats from StatsService.
- `proxy.ts`: `/chat*` requires an authenticated **non-anonymous** user (`isAnonymousEmail` → upgrade flow); `/questions*` → 301 `/chat`.
- `UserDeleted` handlers added in ChatService and StatsService.
- Top navigation: "Questions" → "Chat"; removed Q&A/tags/search links.
- `CLAUDE.md`, READMEs, `docs/`: updated for the new architecture (route table, "Search/Stats skip auth" statement, etc.).

### Unchanged
EstimationService, Keycloak, gateway, guest-account flow (used by planning poker), home page (planning-poker landing).

## 3. ChatService

### 3.1 Data model (`ChatDbContext`, `chatDb`)

```
ChatTopic
  Id              Guid (v7)
  UserId          string
  Title           string
  TitleSource     enum: default | auto | user
  IsPinned        bool
  PinnedAt        DateTime?
  DefaultModelId  string
  CreatedAt       DateTime
  UpdatedAt       DateTime   -- bumped on every new message
  SearchVector    tsvector   -- generated from Title

ChatMessage
  Id               Guid (v7)
  TopicId          Guid (FK, cascade delete)
  Role             enum: user | assistant | system
  Content          text (markdown)
  ModelId          string?   -- assistant messages
  Status           enum: completed | stopped | failed
  PromptTokens     int?
  CompletionTokens int?
  TokensEstimated  bool
  LatencyMs        int?
  TtftMs           int?
  Rating           enum?: up | down
  ParentMessageId  Guid?     -- assistant: id of the user message it answers
  CreatedAt        DateTime
  SearchVector     tsvector  -- generated from Content
```

- Indexes: `(UserId, IsPinned DESC, PinnedAt DESC, UpdatedAt DESC)`; GIN on both `SearchVector`s.
- **Regenerate keeps history:** a new assistant message with the same `ParentMessageId`. The UI shows the latest variant by default with a `‹ n/m ›` switcher. Only the latest variant of each turn is sent as LLM context.
- **Content is markdown, not HTML.** It is never rendered as raw HTML (client uses `react-markdown` without `rehype-raw`), so the HtmlSanitizer rule does not apply; this must be stated in CLAUDE.md alongside the rule.

### 3.2 Model registry

```json
"ChatModels": {
  "Default": "qwen3.5:4b",
  "Models": [
    { "Id": "qwen3.5:4b", "Provider": "ollama", "DisplayName": "Qwen 3.5 4B", "ContextWindow": 32768 }
  ]
},
"ChatProviders": {
  "Ollama": { "Url": "http://localhost:11434" }
}
```

`ChatClientFactory.Get(modelId) → IChatClient` resolves by `Provider`. Adding a cloud provider = register a provider implementation + add config entries (keys via Infisical). Ollama clients run with thinking disabled (`Think=false`), same as the current `LlmService`.

### 3.3 API (all `[Authorize]`; anonymous-email users → 403)

| Method | Path | Notes |
|---|---|---|
| GET | `/chats/models` | Model list for the selector. |
| GET | `/chats/topics?q=&cursor=` | Sidebar; cursor pagination (page size ≤ 50); with `q` → Postgres full-text over titles and message content. |
| POST | `/chats/topics` | Create; optional `modelId`. |
| PATCH | `/chats/topics/{id}` | Rename / pin / unpin / change default model. Rename sets `TitleSource=user`. |
| DELETE | `/chats/topics/{id}` | Delete topic (+ messages). Publishes `ChatTopicDeleted`. |
| GET | `/chats/topics/{id}/messages` | Full history incl. regenerate variants. |
| POST | `/chats/topics/{id}/messages` | **SSE.** Body `{content, modelId}`. |
| POST | `/chats/topics/{id}/messages/{userMessageId}/regenerate` | **SSE.** Optional `modelId`. |
| PUT | `/chats/messages/{id}/rating` | `{rating: up \| down \| null}`. Publishes `ChatMessageRated`. |

- Ownership checked on every request; a foreign topic/message → **404**.
- CRUD = CommandFlow commands/queries in `Features/Topics/` and `Features/Messages/`, returning `Result<T>`. Controllers only delegate to `ISender`.
- Streaming endpoints: the handler returns `IAsyncEnumerable<ChatStreamEvent>`; the controller serialises it as SSE.

**SSE events**

| Event | Payload |
|---|---|
| `start` | `{userMessageId, assistantMessageId, modelId}` |
| `delta` | `{text}` |
| `done` | `{usage: {promptTokens, completionTokens, estimated}, latencyMs, ttftMs}` |
| `error` | `{code, message}` |

### 3.4 Generation flow

1. Browser `fetch POST /api/chat/{topicId}/stream`. The Next route handler reads the session JWT, forwards to `API_URL/chats/topics/{id}/messages`, pipes the upstream `ReadableStream` back unbuffered, and forwards `request.signal` so client abort cancels upstream.
2. ChatService validates: ownership, model exists, content length 1–16 000 chars, rate limits, per-user generation lock.
3. Persists the user message in its own commit and emits `start`.
4. Builds context: full topic history (latest variant per turn), trimmed from the oldest end using a `chars/4` token estimate to `ContextWindow − reserve`. Streams `IChatClient.GetStreamingResponseAsync` → `delta`; records TTFT.
5. Finalise (with `CancellationToken.None`): in one EF transaction with the Wolverine outbox, persist the assistant message and publish `ChatMessageCompleted`. Status:
   - **completed**: normal end, emits `done`.
   - **stopped**: client disconnected (`HttpContext.RequestAborted`); partial text saved if non-empty.
   - **failed**: timeout or provider error; partial text saved; emits `error`.
6. Usage from provider `UsageDetails` (Ollama `prompt_eval_count`/`eval_count`); otherwise estimate and set `TokensEstimated`.

**Timeouts** (`ChatOptions`): TTFT 60 s (cold model), total 5 min.

### 3.5 Auto-title

A Wolverine handler in ChatService consumes `ChatMessageCompleted`. When it is the first completed exchange of a topic and `TitleSource=default`, it makes a short non-streaming LLM call (default model, ≤ 8 words, plain text), then saves the title with `TitleSource=auto`. Failures are logged and ignored (title stays "New chat"). The webapp picks up the title via `router.refresh()` after `done`.

### 3.6 Limits (Redis)

- One active generation per user (lock with TTL = total timeout): concurrent request → **409** `generation_in_progress`.
- Sliding-window quotas, defaults **20/min** and **500/day** per user (`ChatOptions`): exceeded → **429** with `Retry-After`.

### 3.7 Events

```csharp
record ChatTopicCreated(Guid TopicId, string UserId, string ModelId, DateTime Created);
record ChatTopicDeleted(Guid TopicId, string UserId, DateTime Deleted);
record ChatMessageCompleted(Guid MessageId, Guid TopicId, string UserId, string ModelId,
    ChatMessageStatus Status, int PromptTokens, int CompletionTokens, bool TokensEstimated,
    int LatencyMs, int? TtftMs, bool IsRegenerate, bool IsFirstExchange, DateTime Completed);
record ChatMessageRated(Guid MessageId, string UserId, string ModelId,
    ChatRating? Previous, ChatRating? Current, DateTime Rated);
```

All published via the durable outbox, routed by `UseConventionalRouting()`.

### 3.8 User deletion

`UserDeletedHandler`: `ExecuteDeleteAsync` on the user's topics (messages cascade).

## 4. Statistics (StatsService, Marten)

### 4.1 Event intake
Handlers append `ChatMessageCompleted`, `ChatTopicCreated`, `ChatTopicDeleted`, `ChatMessageRated` to Marten streams (stream id = userId). Inline projections:

| Document | Id | Fields | Used by |
|---|---|---|---|
| `UserDailyChatStats` | `userId:yyyy-MM-dd` | messages, topicsCreated, promptTokens, completionTokens, `Dictionary<string,int> byModel` | personal stats, heatmap, favourite model |
| `ModelDailyStats` | `model:yyyy-MM-dd` | messages, tokensIn/Out, latencySum/Count, ttftSum/Count, latency histogram (fixed buckets), completed/stopped/failed, up/down | admin: p50/p95, error rate, quality |
| `DailyActiveUser` | `yyyy-MM-dd:userId` | marker | DAU = count per date |
| `GlobalDailyStats` | `yyyy-MM-dd` | messages, topicsCreated, tokens | admin + public aggregates |

Rating changes apply `−previous / +current`.

### 4.2 Endpoints
- `GET /stats/chat/public?days=7`: anonymous, FusionCache 5 min. Weekly chats/messages, top models by usage. No personal data.
- `GET /stats/me?days=365`: authenticated. Totals, favourite model, daily series for the heatmap.
- `GET /stats/admin/overview?days=30`, `GET /stats/admin/models?days=30`: `[Authorize(Roles = "admin")]`. DAU, messages/tokens per day, model distribution, p50/p95 latency & TTFT (from histogram buckets), failed/stopped share, 👍 share.

StatsService adds `ConfigureKeycloakFromSettings()` + `AddKeyCloakAuthentication()`.

### 4.3 User deletion
Delete the user's `UserDailyChatStats` and `DailyActiveUser` docs (`DeleteWhere`) and archive the user's stream. Global/model aggregates are kept (no personal data).

### 4.4 Out of scope
Exact percentiles, dollar cost (Ollama only), any content analytics.

## 5. Webapp

### 5.1 Routes
- `(main)/chat/layout.tsx`: full-height two-column layout inside `LayoutShell`, without the right sidebar.
- `/chat`: empty state with model selector + composer. First send: `createTopic` → `router.replace('/chat/{id}')` → start stream.
- `/chat/[topicId]`: server component loads history; client `ChatWindow` handles streaming.

```
┌───────────────┬──────────────────────────────────────┐
│ [+ New chat]  │  Topic title ✎        [Model ▾]      │
│ 🔍 search     │──────────────────────────────────────│
│ 📌 Pinned     │   user bubble                        │
│   • topic A   │   assistant (markdown, code, copy)   │
│ Today         │     👍 👎 ↻ regenerate  ‹1/2›         │
│   • topic B ⋯ │                                      │
│ Previous 7d   │──────────────────────────────────────│
│   • topic C   │ [textarea, Enter=send, ⇧Enter=nl] ■/➤│
└───────────────┴──────────────────────────────────────┘
```

### 5.2 Components
- `TopicSidebar`: pinned first, then date groups (Today / Yesterday / Previous 7 days / Older); infinite scroll by cursor; `⋯` menu (Pin/Unpin, inline Rename, Delete via existing `ConfirmDeleteDialog`); 300 ms debounced search replacing the groups with results; HeroUI Drawer on mobile.
- `ChatWindow`, `MessageList`, `MessageBubble`, `Composer`, `ModelSelect`: `react-markdown` + `remark-gfm` + code highlighting (rehype-highlight or shiki), copy button on code blocks; auto-scroll only when the user is at the bottom; ➤ becomes ■ Stop while streaming; "model is loading" indicator until the first `delta`.

### 5.3 State and data
- Topic CRUD and rating: server actions in `chat-actions.ts` via `fetchClient`, `revalidatePath('/chat', 'layout')`.
- Streaming: `useChatStream(topicId)`, using `fetch` + SSE parser over `ReadableStream`, `AbortController`, state `idle | streaming | error`. In-flight messages (optimistic user message + assistant draft) live in zustand `useChatStore`; after `done`, `router.refresh()` reloads the persisted version and title.
- Zod schemas for requests and SSE events in `lib/schemas/chat.ts`.
- Selected model: persisted per topic (`DefaultModelId`); for new chats in `localStorage`.

### 5.4 Errors in UI
- Start-of-request failures (403/404/409/429): toast; composer text preserved.
- Mid-stream `error` or network drop: partial text + "interrupted" badge + Retry (= regenerate).

### 5.5 Profile, admin, sidebar
- Profile: totals cards, activity heatmap, favourite model (replaces reputation).
- `/admin/stats`: new `AdminNav` tab; charts (Recharts, semantic-token colours) + per-model table.
- `LayoutShell` right sidebar: "Popular models this week" widget (replaces TrendingTags/TopUsers).

## 6. Design-System Audit

### 6.1 Problem
Light theme violates STYLE.md's "lighter = closer" rule: `background = content1 = #FFFFFF`, cards `content2 = #f4f4f5` are *darker* than the canvas and only ~4 % apart, so pages compensate with `border border-content3` (e.g. `PlanningPokerLanding.tsx` cards), which §5 Border Policy forbids. Some pages also use `bg-content1` as the page canvas instead of `bg-background`.

### 6.2 Fix
- **6a. Tokens** (`lightTheme` in `src/lib/theme/colors.ts`): grey canvas, white cards. Target ladder: canvas `zinc-100` → chrome `zinc-50` → card `#ffffff` (+ `shadow-raise-*`) → interactive/sunken `zinc-100/200` (+ `shadow-inset-*`). Final values tuned against screenshots; every `foreground-*` text token used on each level must meet WCAG AA.
- **6b. `components/ui/Surface.tsx`**: `level: 1 | 2 | 3`, `variant: "raised" | "sunken"`; encapsulates the `bg-contentN` + shadow pair, no border by default. All card-like blocks migrate to it; the chat UI is built on it from day one.
- **6c. `npm run lint:design`** (in CI) fails on: `bg-content*` + `border border-content*` on the same element; hex colours in `className`/`style`; `bg-content1` used as a page canvas.
- **6d. Visual pass** (built-in browser; light + dark; desktop + mobile) with a checklist (surface level, redundant borders, text contrast, hover shadows) for: `/`, `/planning-poker`, `/planning-poker/new`, `/planning-poker/[roomId]`, `/profiles/[id]`, `/admin/users`, `/admin/stats`, `/chat`, `/chat/[id]`, `/auth-gate`, `login`, `signup`, `forgot-password`, `reset-password`, `verify-email`, `not-found`, `error`. Before/after screenshots in the PR.
- **6e. STYLE.md**: separate light-theme ladder table, `Surface` usage, remove stale Q&A examples (QuestionCard, TrendingTags, TopUsers).

## 7. Delivery Phases

Each phase = one PR into `development`; staging must be green after each. Production gets everything in one `development → main` release after phase 5.

| Phase | Scope |
|---|---|
| 0 | Design-system foundation: 6a tokens, 6b `Surface`, 6c lint rule; fix violations it flags on surviving pages. |
| 1 | ChatService backend (§3) + AppHost (`chatDb`, Ollama reference, YARP `/chats`) + k8s base/overlays + CI job. Q&A still present. |
| 2 | Webapp chat (§5.1–5.4), "Chat" nav item. |
| 3 | Statistics (§4) + profile, `/admin/stats`, sidebar widget (§5.5). |
| 4 | Q&A removal (§2 Removed), `/questions*` → 301, k8s/terraform cleanup, drop DBs and Marten Q&A streams; docs/CLAUDE.md update. |
| 5 | Design audit: 6d visual pass and fixes, 6e STYLE.md. |

**Production cutover:** after merging to `main`, `kubectl delete` the removed services' deployments/services/ingress rules (Kustomize `apply` does not prune them); drop `questionDb`/`voteDb`. Verify the shared Ollama in `infra-production` can handle interactive load (CPU/GPU sizing, `OLLAMA_NUM_PARALLEL`).

**Ingress/gateway:** SSE requires `proxy-read-timeout ≥ 300s` and `proxy-buffering off` on the NGINX ingress for `/chats`; verify YARP does not buffer or time out locally.

## 8. Testing

- **Unit** (`tests/Overflow.UnitTests`): context trimming, rate limiter (fake time), completion → status mapping, Marten projections (event → document, incl. rating ±), histogram → p50/p95. Loggers via `FakeLogger<T>`.
- **Integration** (Testcontainers Postgres + Redis; Docker-gated, flagged when skipped): CRUD + ownership isolation (foreign topic → 404), SSE endpoint with a fake `IChatClient` for completed / stopped (abort) / failed, outbox publication in the same transaction. No real Ollama in tests.
- **Webapp**: SSE parser and `useChatStream` unit tests (Vitest; add if not configured), `lint:design` in CI, manual run in Aspire with real Ollama.

## 9. Risks

- `qwen3.5:4b` on CPU is slow (TTFT in tens of seconds): the "model is loading" indicator and the 60 s TTFT timeout cover this.
- Thinking models emit empty content if thinking is on: keep `Think=false`.
- Long SSE connections cut by ingress/gateway timeouts: see §7.
- Single shared Ollama is a contention point: the per-user generation lock + quotas limit the blast radius.
