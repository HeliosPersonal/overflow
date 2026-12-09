# Chat tool-calling loop and web search — design

Date: 2026-12-09
Scope: ChatService + webapp chat + AppHost/k8s. First tool is `web_search`; the tool loop is the foundation for later tools (file RAG, code interpreter, memory).

## Decisions

| Topic | Decision |
|---|---|
| Search provider | Self-hosted SearXNG container (no API keys, queries stay inside our infra) |
| Persistence | Sources are stored on the assistant message (jsonb). Raw page text is never stored |
| Trigger | UI toggle in the composer; when on, the model decides whether to call `web_search` |
| Loop | `FunctionInvokingChatClient` from Microsoft.Extensions.AI (`UseFunctionInvocation()`), max 3 iterations |

## Out of scope (v1)

- `fetch_url` (page reading): adds SSRF and prompt-injection surface, separate follow-up.
- User-selectable search engines.
- Search for guests (chat is full accounts only already).
- Storing a full tool-call log or replaying tool results into later turns.

## Backend (ChatService)

### Tool loop

- `ModelRegistry.GetClient` wraps the Ollama client with `UseFunctionInvocation()` (`MaximumIterationsPerRequest = 3`).
- `ChatModels:Models[]` gets a `SupportsTools` flag. The default `qwen3.5:4b` is not trusted to call tools reliably; a 7–14B model with `SupportsTools: true` is added to the config for web search.
- `ChatOptions.Tools` contains `web_search` only when the request has `webSearch: true` and the model has `SupportsTools`. Otherwise the request is rejected with 400 (`tools_not_supported`).

### GenerationRunner changes

`GenerationRunner` currently assumes one model call per reply. Required changes:

1. **Usage must be summed.** Each loop iteration yields a `UsageContent`; the runner currently overwrites `usage`. Sum prompt and completion tokens across all iterations, otherwise StatsService under-counts.
2. **TTFT timeout.** The TTFT timer is cancelled on the first text delta. A tool call delays the first token, so the timer is cancelled on the first `FunctionCallContent` as well, and the search call gets its own timeout (`Search:TimeoutSeconds`). `TotalTimeoutSeconds` still applies to the whole generation.
3. **Events.** `FunctionCallContent` in the stream becomes a `tool_start` SSE event, `FunctionResultContent` becomes `tool_end`. Sources from every `tool_end` are collected and persisted with the message in the same transaction as `ChatMessageCompleted`.
4. A message with only tool calls and no final text is still `empty_response` (existing behaviour).

### web_search tool

- `Llm/Tools/WebSearchTool.cs`: an `AIFunction` with parameter `query` (string, trimmed, max 256 chars). Returns up to 5 results `{title, url, snippet}`; snippets are truncated to a fixed length.
- `ISearchProvider` with one implementation, `SearxngSearchProvider` (HTTP `GET {Url}/search?q=...&format=json`). The interface exists for testing.
- Provider failure or timeout is returned to the model as a short tool-result text (not an exception), so the model can answer without search; `tool_end` carries `failed: true`.
- Search results are untrusted. The system prompt states that tool output is data, not instructions, and the model must cite sources by number.
- Limits: max 3 tool calls per reply (loop cap) and a per-user daily search quota in Redis (same mechanism as the message quotas, `Search:DailyLimit`). Quota exhaustion is returned to the model as a tool-result text and flagged `failed` in `tool_end`.

### Request and response contract

- Stream and regenerate bodies get `webSearch: boolean` (default `false`).
- New SSE events (old clients ignore unknown events):
  - `tool_start`: `{ id, name, query }`
  - `tool_end`: `{ id, sources: [{ title, url, snippet }], failed }`
- Message DTO gains `sources` (nullable list) and `searchQueries` (nullable list of strings).

### Database

- `Message.Sources` (jsonb, nullable) and `Message.SearchQueries` (jsonb, nullable), assistant messages only. One EF migration: `dotnet ef migrations add AddMessageSources --project Overflow.ChatService --context ChatDbContext`.
- Sources are not included in `ContextBuilder` output; later turns see only the final assistant text. This keeps the 32k window under control.
- No new contract in `Overflow.Contracts`; `ChatMessageCompleted` is unchanged.

## Webapp

- `src/lib/schemas/chat.ts`: request schema gets `webSearch`; SSE parser handles `tool_start` and `tool_end`; message schema gets `sources` and `searchQueries`.
- Route handlers `src/app/api/chat/[topicId]/stream` and `.../regenerate/[userMessageId]` forward `webSearch`.
- `Composer.tsx`: "Web search" toggle, hidden when the selected model has no `SupportsTools` (model list DTO exposes the flag). State lives in `useChatStore`.
- `useChatStream` / `MessageBubble`: while searching show "Searching: <query>…", afterwards collapse to "Found N sources". Below the reply a compact "Sources" block lists domain + title links (`target="_blank"`, `rel="noopener noreferrer"`).
- Styling uses semantic tokens only. Markdown is still rendered with `react-markdown` without `rehype-raw`; titles and snippets are plain text.

## Infrastructure

- AppHost: `searxng/searxng` container with a mounted `settings.yml` (`search.formats: [html, json]`, limiter disabled for internal traffic, a small set of neutral engines). ChatService gets `.WithReference(...)` and `ChatProviders__Search__Url`.
- k8s: new base dir for SearXNG with config in a ConfigMap and a ClusterIP Service, no ingress (not exposed outside the cluster); entries in both overlays. A custom image is not needed, so no CI image-matrix entry.
- Staging and production use their own SearXNG instance in the cluster; `Search:Url` is set in `appsettings.Staging.json` / `appsettings.Production.json`.

## Testing

- Unit (`FakeLogger<T>` for logging asserts): `SearxngSearchProvider` against a fake HTTP handler (parsing, truncation, 5-result cap, timeout, non-200); `WebSearchTool` (query validation, provider failure returned as text, quota exhaustion).
- `GenerationRunner`: a stream with a function call produces `tool_start`, `tool_end`, `delta`, `done`; usage is summed across iterations; TTFT timer does not fire during a search; sources are persisted.
- Redis quota tests are Docker-gated and will be flagged as skipped when Docker is unavailable.
- Manual check against a real Ollama 7–14B model with `webSearch: true`, since fake clients cannot validate real tool-calling behaviour.

## Decisions taken in the implementation plan

See `docs/superpowers/plans/2026-12-09-chat-web-search.md`, section "Decisions made at plan time":

- Tools model: `qwen3:8b` (must be pulled into every Ollama, including the shared one in `infra-production`).
- `Search:TimeoutSeconds` = 8, `Search:DailyLimit` = 50.
- `Message.SearchQueries` is a native `text[]` column (not jsonb); `Sources` is jsonb.
- SearXNG keeps its default engine set; the signing key is supplied via the `SEARXNG_SECRET` environment variable, never stored in the repo.
