# Chat models admin page and shared model catalog — design

Date: 2026-12-09
Scope: ChatService (catalog, admin API, Ollama management), a shared database in `infra-production`, a new `/admin/models` page in the webapp, Terraform/AppHost/CI wiring.

## Goal

All control over chat models moves from `appsettings` into the admin panel. The model catalog is shared between staging and production: both environments read and write the same store, so a model is added, enabled or removed once.

## Decisions

| Topic | Decision |
|---|---|
| Storage | A new database `shared_chat_models` on the Postgres in `infra-production`, read and written by the ChatService of both environments |
| Service placement | Inside ChatService: a second DbContext (`ModelsDbContext`) with its own connection string, plus `/chats/admin/*` endpoints. No new microservice |
| Admin scope | Basic settings, Ollama management (list/pull/delete), per-model visibility. Per-model limits are out of scope |
| Config migration | One-time seed from `appsettings` into an empty catalog, then it is only a seed: the section is renamed `ChatModelsSeed` and deleting it from the repo is a later follow-up. An in-memory snapshot keeps chat working if the database is unreachable |
| Edit access | Admins of both environments can edit (one shared store). The page warns that changes apply to both environments |

## Out of scope

- Per-model limits (max output tokens, message quotas).
- Cancelling an Ollama pull.
- An audit-log UI (only `UpdatedBy`/`UpdatedAt` columns are stored).
- Providers other than Ollama.

## Data model (database `shared_chat_models`)

Table `chat_models`:

| Column | Notes |
|---|---|
| `Id` (text, PK) | Ollama tag, e.g. `qwen3:8b` |
| `DisplayName` | Shown in the selector |
| `Provider` | `ollama` (the only supported value) |
| `ContextWindow` | Range 512–2,000,000 |
| `SupportsTools` | Required for web search |
| `Enabled` | Disabled models are hidden and rejected |
| `Visibility` | `All` or `AdminsOnly` |
| `IsDefault` | Exactly one row; enforced by a partial unique index on `IsDefault = true` |
| `SortOrder` | Display order |
| `UpdatedBy`, `UpdatedAt` | Author and time of the last change |
| concurrency token | Postgres `xmin`; a conflicting edit returns 409 |

Table `model_pulls`: `Name` (PK), `Status` (`running`, `completed`, `failed`, `interrupted`), `Completed`, `Total`, `Error`, `UpdatedAt`. At most one active pull per model.

Migrations of this database are applied at startup by the ChatService of both environments, so staging can run a newer schema than production. **Rule: only additive migrations** (add a column or table; never drop, rename or narrow). This rule is recorded in `CLAUDE.md`.

## Runtime behaviour

- `IModelRegistry` stays synchronous but is backed by an in-memory snapshot. A background service refreshes it every 30 s; a local admin write refreshes it immediately. Other pods and the other environment converge within 30 s.
- If the database is unreachable the last good snapshot stays in use; chat keeps working. An empty catalog at first start is seeded from the `appsettings` `ChatModelsSeed` section (idempotent; formerly `ChatModels`). Deleting that section from the repo is a later follow-up, after the first seed ran in both environments.
- The client cache in `ModelRegistry` is keyed by model id plus `SupportsTools`, because the flag decides whether the function-invocation wrapper is applied.
- `GET /chats/models` returns only `Enabled` models; non-admins additionally only `Visibility = All`. `Send` and `Regenerate` reject a disabled or `AdminsOnly` model for non-admins with `unknown_model`, so it cannot be called directly.
- Existing topics and messages reference models by text id; disabling or deleting a model never breaks history, and the selector falls back to the default model.

## Admin API (ChatService)

New `AdminModelsController`, route `chats/admin/*`, `[Authorize(Roles = "admin")]` together with the `FullAccount` policy, proxied through YARP like the rest of `/chats/*`.

Catalog:
- `GET /chats/admin/models`: the full catalog including disabled entries. The "installed" flag and pull status are not part of this response: the webapp joins it with `GET /chats/admin/ollama/models` and `GET /chats/admin/ollama/pulls`.
- `POST /chats/admin/models`, `PUT /chats/admin/models`, `DELETE /chats/admin/models?id=...`. Model ids can contain `/` and `:`, so ids travel in the request body or the query string, never as route segments.
- `PUT /chats/admin/models/default` (id in the body): atomic swap of the default flag.

Rules enforced on every write:
- The default model cannot be disabled, set to `AdminsOnly`, or deleted.
- The default model must be `Enabled` and `Visibility = All`.
- `Chat:ReserveTokens` must be smaller than `ContextWindow` (today this is only checked at startup).
- At least one enabled model with `Visibility = All` must remain.

Ollama (address from the existing `ChatProviders:Ollama:Url`):
- `GET /chats/admin/ollama/models`: installed models (name, size, modified), for the add-model picker.
- `POST /chats/admin/ollama/pull`: returns 202 and starts the pull as a background task inside ChatService (not tied to the HTTP request). Progress is written to `model_pulls`, so every pod and both environments see it. A `running` row with `UpdatedAt` older than 2 minutes is reported as `interrupted` (pod restarted mid-pull).
- `GET /chats/admin/ollama/pulls`: current and recent pulls, polled every 2 s by the UI while any is running.
- `DELETE /chats/admin/ollama/models?name=...`: removes the weights, but is refused while the model is enabled in the catalog. The weights are shared by both environments.

## Webapp

- New tab "Models" in `AdminNav` and page `/admin/models`.
- Table: name and id, "installed" badge, tools, visibility, `Enabled` switch, default radio, edit and delete actions.
- "Add model" dialog: pick an installed model or type a tag, with an optional "pull now" and a progress bar.
- A banner at the top: the list is shared by staging and production, changes apply to both within about 30 s.
- Destructive actions (delete, disabling the active model) use the existing `ConfirmDeleteDialog`.
- Server actions in `src/lib/actions/admin-models-actions.ts` through `fetchClient`; zod schemas in `src/lib/schemas/admin-models.ts`; semantic color tokens only; `ChatModel` in the chat UI keeps its current shape.

## Infrastructure

- Terraform creates `shared_chat_models` (Terraform never drops databases).
- `ConnectionStrings__modelsDb` is added to the Terraform-managed ConfigMap `overflow-infra-config` of both namespaces (that is where the other database addresses come from, not Infisical) and points at the same database. The key is spelled this way, not `CONNECTION_STRINGS__MODELS_DB`, because ConfigMap env vars use the plain env-var provider and only this spelling maps to `ConnectionStrings:modelsDb`.
- AppHost gets a local `modelsDb` database and passes the connection string to ChatService.
- No readiness health check for the shared database: the snapshot refresh logs a warning, and chat stays in rotation on the last good snapshot, when the database is down.

## Testing

- Unit: catalog rules (default invariants, reserve-vs-context validation, last-visible-model rule), visibility filtering, pull state machine (running → completed/failed/interrupted) against a fake Ollama client.
- Integration (Docker-gated, to be flagged when skipped): catalog repository with the partial unique index and concurrency conflict, idempotent seed, snapshot refresh and last-good fallback when the database is unreachable, `Send`/`Regenerate` rejection of hidden models for non-admins.
- Webapp: vitest for schemas and action helpers.
- Manual check against a real Ollama: pull a small model from the page and see the progress, add it, make it the default, confirm the selector in both environments updates within 30 s.

## Risks

- Edits are possible from both environments, so a wrong change in staging immediately affects production. Mitigations: the page banner, confirmation dialogs, and the rules above that prevent removing the default or the last visible model.
- A newer staging schema hits production at once; hence the additive-only migration rule.
- `ChatService` must keep working with an old snapshot when the shared database is down; the fallback is covered by an integration test.
