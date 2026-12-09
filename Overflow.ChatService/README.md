# Overflow.ChatService

Private, per-user LLM chat topics. Route: `/chats/*` (YARP locally, NGINX ingress in k8s).

## Endpoints
| Method | Path | Notes |
|---|---|---|
| GET | `/chats/models` | Model list (`ChatModels` config) |
| GET | `/chats/topics?q=&cursor=` | Pinned + cursor-paged topics; `q` = full-text search |
| POST | `/chats/topics` | `{modelId?}` |
| PATCH | `/chats/topics/{id}` | `{title?, isPinned?, defaultModelId?}` |
| DELETE | `/chats/topics/{id}` | |
| GET | `/chats/topics/{id}/messages` | History incl. regenerate variants |
| POST | `/chats/topics/{id}/messages` | **SSE** `{content, modelId?}` → `start`, `delta`*, `done` \| `error` |
| POST | `/chats/topics/{id}/messages/{userMessageId}/regenerate` | **SSE** `{modelId?}`; latest turn only |
| PUT | `/chats/messages/{id}/rating` | `{rating: "up" \| "down" \| null}` |

All endpoints require a non-guest Keycloak user (`FullAccount` policy). Foreign resources return 404.

## Behaviour
- Quotas (Redis): `Chat:MessagesPerMinute` / `Chat:MessagesPerDay` → 429 + `Retry-After`; one generation per user → 409.
- Timeouts: `Chat:TtftTimeoutSeconds`, `Chat:TotalTimeoutSeconds`.
- Outcome of every generation is persisted (`completed` / `stopped` / `failed`) and published as `ChatMessageCompleted` via the durable outbox.
- Auto-title: `TopicTitleHandler` consumes `ChatMessageCompleted` for the first exchange.
- Adding a model: append to `ChatModels:Models`. Adding a provider: extend `ChatProviders.Supported` and `ModelRegistry.GetClient`.

## Events
Publishes `ChatTopicCreated`, `ChatTopicDeleted`, `ChatMessageCompleted`, `ChatMessageRated`. Consumes `UserDeleted`, `ChatMessageCompleted` (auto-title).
