# Phase 2 — Webapp Chat UI Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ship the private ChatGPT-style chat in the webapp (`/chat`, `/chat/[topicId]`): topic sidebar, markdown message list, composer with model picker, SSE token streaming with Stop/Regenerate, rating, and the error states from spec §5.4 — on top of the Phase 1 `Overflow.ChatService`.

**Architecture:** Server actions (`lib/actions/chat-actions.ts` via `fetchClient`) own all non-streaming calls. Streaming goes browser → **Next.js route handler** (`app/api/chat/...`, attaches the session JWT, pipes the upstream SSE body unbuffered) → gateway → ChatService. All protocol/state logic is pure TypeScript in `src/lib/chat/*` (SSE parser, stream client, reducer, error mapping, turn grouping) and unit-tested with Vitest; React components are thin and verified with `tsc` + `lint` + `lint:design` + a manual browser pass.

**Tech Stack:** Next.js 16 (App Router), React 19, TypeScript, HeroUI v3 (+ local wrappers in `src/components/ui/`), Tailwind 4 tokens, `Surface`, zustand 5, zod 4, Vitest 5 (node env), new deps `react-markdown` + `remark-gfm` + `rehype-highlight`.

**Spec:** `docs/superpowers/specs/2026-12-09-chat-rework-design.md` (§3.3, §3.4, §5, §8). **Roadmap:** `docs/superpowers/plans/2026-12-09-chat-rework-roadmap.md` (execution model + model budget).

---

## Execution model and model budget

Run per the roadmap: one fresh implementer subagent per task, then spec-compliance and code-quality review. **Sonnet at most; never Opus.** Each task below states its model. Haiku tasks have complete code in the plan (copy/paste + run commands). If a Haiku implementer fails a task twice, re-dispatch on Sonnet.

Work happens in the worktree `/Users/vmelnichenko/personal/overflow-phase2` on branch `feature/chat-phase-2-webapp-chat-ui` (already contains Phase 0 `Surface`/`lint:design`/vitest and Phase 1 ChatService). All webapp commands run from `webapp/`.

**Access blockers (checked up front):** none external. Needs: Node + `npm` (registry access for 3 packages in Task 2), `dotnet` for Task 1, Docker for the Docker-gated test in Task 1 (flag it as skipped if absent), and — for the manual pass in Task 21 — Aspire (`cd Overflow.AppHost && dotnet run`) with Ollama + Keycloak + a non-guest test account. No Jira/Confluence/Azure needed.

## Key decisions (read before starting)

1. **SSE transport: Next.js route-handler proxy, not a direct browser→gateway call.** In this repo the session JWT lives in an httpOnly NextAuth cookie that is only readable server-side (`auth()` → `session.accessToken`); `API_URL` is a server-only env var (not `NEXT_PUBLIC_*`, and in k8s it points at an in-cluster address). A direct browser call would need the token exposed to JS plus CORS on the gateway. The proxy (`src/app/api/chat/[topicId]/stream/route.ts` and `.../regenerate/[userMessageId]/route.ts`) reuses `auth()` exactly like `app/api/estimation/proxy.ts`, forwards `request.signal` so a client abort cancels the upstream request (ChatService then records `stopped`), and returns the upstream `ReadableStream` unbuffered with `Cache-Control: no-cache, no-transform` + `X-Accel-Buffering: no`. Server actions cannot stream, so they are not used for generation.
2. **No server `GET /chats/topics/{id}` exists in Phase 1** (the §3.3 table lacks it), but `/chat/[topicId]` needs the title and `defaultModelId` for deep links to topics outside the first sidebar page. Task 1 adds that one small read endpoint to ChatService (additive; Phase 1 stays valid).
3. **Streaming logic lives outside React.** `streamChat()` (async generator over `fetch` + SSE parser + zod validation), `streamReducer` and `useChatStore` are plain TS and unit-tested; `useChatStream` only wires them to `router.refresh()`, toasts and `AbortController`.
4. **Draft/persisted reconciliation.** The optimistic user message and assistant draft live in `useChatStore`. After the stream ends the page is refreshed; the draft stays visible until the refreshed `messages` prop contains the draft's `assistantMessageId` (then `reset`). A second refresh at +1.5 s covers the "stopped" race (ChatService persists the stopped message after the abort), and the first exchange of a topic gets extra refreshes at +5 s and +12 s because the auto-title is generated asynchronously after `done` (spec §3.5 says "after done" — the title usually is not ready at that instant).
5. **New-chat flow:** `/chat` creates the topic (`createTopic`), stores `{topicId, content, modelId}` in `useChatStore.pendingStart`, `router.replace('/chat/{id}')`; `ChatWindow` mount takes the pending start and streams. (`setTimeout(0)` guard so React StrictMode's mount/unmount/mount does not abort the stream.)
6. **Composer text is cleared only when the stream's `start` event arrives** (spec §5.4: "composer text preserved" on 403/404/409/429). For the new-chat flow, if the stream fails to start after navigation, `ChatWindow` re-seeds its composer with the lost text.
7. **Markdown safety:** `react-markdown` **without** `rehype-raw` (raw HTML is rendered as inert text, `javascript:` URLs are dropped by the default `urlTransform`); links get `rel="noopener noreferrer nofollow" target="_blank"`. No `HtmlSanitizer` needed (spec §3.1). User bubbles are plain text, never markdown.
8. **Guests (403):** `proxy.ts` redirects `isAnonymous` sessions off `/chat*` to `/profiles/{id}?reason=chat` (that page already hosts `UpgradeAccountForm`). If a 403 still reaches the UI (expired claim, race), `ChatGuestBanner` shows an "Upgrade your account" CTA linking to the same page.
9. **Colours:** no hex anywhere in TSX; syntax highlighting maps `.hljs-*` classes to theme CSS variables in `globals.css`. All cards use `Surface`.
10. **Q&A is untouched** (Phase 4 removes it). The sidebar nav simply gains a "Chat" entry.

## Backend/API facts the plan relies on (verified in Phase 1 code)

- Gateway paths under `/chats/*`; enums serialise as **camelCase strings** (`"user"|"assistant"|"system"`, `"completed"|"stopped"|"failed"`, `"up"|"down"`); property names camelCase.
- `ModelDto{id, displayName, provider, contextWindow, isDefault}`; `TopicDto{id, title, isPinned, defaultModelId, updatedAt}`; `TopicListDto{pinned[], items[], nextCursor}` (search `q` returns `pinned: []`, `nextCursor: null`, ≤50 items; cursor is only used without `q`); `MessageDto{id, role, content, modelId, status, rating, parentMessageId, promptTokens, completionTokens, createdAt}` ordered by `createdAt`, includes all regenerate variants.
- `PATCH /chats/topics/{id}` body `{title?, isPinned?, defaultModelId?}`; `POST /chats/topics` body `{modelId?}` → `201 TopicDto`; `DELETE` → 204; `PUT /chats/messages/{id}/rating` body `{rating: "up"|"down"|null}` → 204.
- `POST /chats/topics/{id}/messages` body `{content, modelId}`; `POST /chats/topics/{topicId}/messages/{userMessageId}/regenerate` body `{modelId?}` (the route param is the **user** message id; only the latest turn can be regenerated → otherwise 400 `not_latest_turn`).
- SSE events: `start{userMessageId, assistantMessageId, modelId}`, `delta{text}`, `done{usage{promptTokens, completionTokens, estimated}, latencyMs, ttftMs}`, `error{code, message}`.
- Pre-stream failures are plain JSON `{code, message}`: 400 validation (`unknown_model`, `content_required`, `content_too_long`, `not_latest_turn`, …), 403 (guest, empty body), 404 (`topic_not_found`/`message_not_found`), 409 `generation_in_progress`, 429 `rate_limited` with `Retry-After` seconds.
- `fetchClient<T>(url, method, {body})` supports GET/POST/PUT/DELETE only and calls `notFound()` on 404 → Task 9 adds `PATCH` and an `allow404` option.

## File structure

| File | Action | Responsibility | Task |
|---|---|---|---|
| `Overflow.ChatService/Features/Topics/Queries/GetTopic.cs` | Create | `GetTopicQuery` + handler | 1 |
| `Overflow.ChatService/Controllers/TopicsController.cs` | Modify | `GET /chats/topics/{id}` | 1 |
| `tests/Overflow.ChatService.Tests/Integration/GetTopicTests.cs` | Create | Docker-gated handler tests | 1 |
| `webapp/package.json` | Modify | markdown deps | 2 |
| `webapp/src/lib/types/chat.ts` | Create | Response DTO types | 3 |
| `webapp/src/lib/schemas/chat.ts` | Create | Request schemas, SSE event schemas + `parseChatStreamEvent` | 3 |
| `webapp/src/lib/chat/sse.ts` | Create | Incremental SSE parser + `readSseFrames` | 4 |
| `webapp/src/lib/chat/errors.ts` | Create | HTTP/stream error → `ChatErrorInfo` mapping | 5 |
| `webapp/src/lib/chat/stream-client.ts` | Create | `streamChat()` generator, `ChatRequestError` | 6 |
| `webapp/src/lib/chat/streamReducer.ts` | Create | Pure draft reducer | 7 |
| `webapp/src/lib/hooks/useChatStore.ts` | Create | zustand store wrapping the reducer + `pendingStart` | 7 |
| `webapp/src/lib/chat/dates.ts`, `turns.ts`, `topic-list.ts`, `model-select.ts`, `scroll.ts` | Create | Pure helpers (+ `*.test.ts`) | 8 |
| `webapp/src/lib/fetchClient.ts` | Modify | `PATCH`, `allow404` | 9 |
| `webapp/src/lib/actions/chat-actions.ts` | Create | Server actions for topics/messages/rating | 9 |
| `webapp/src/lib/chat/proxy-helpers.ts`, `stream-proxy.ts` | Create | Header filtering + upstream forwarder | 10 |
| `webapp/src/app/api/chat/[topicId]/stream/route.ts` | Create | Send SSE proxy | 10 |
| `webapp/src/app/api/chat/[topicId]/regenerate/[userMessageId]/route.ts` | Create | Regenerate SSE proxy | 10 |
| `webapp/src/proxy.ts` | Modify | Protect `/chat*`, guests → upgrade | 11 |
| `webapp/src/components/SideMenu.tsx` | Modify | "Chat" nav entry | 11 |
| `webapp/src/components/LayoutShell.tsx` | Modify | Chat mode: no right sidebar, no page scroll | 11 |
| `webapp/src/lib/hooks/useChatStream.ts` | Create | send/regenerate/stop wiring | 12 |
| `webapp/src/lib/hooks/useDebouncedValue.ts` / `useStickToBottom.ts` | Create | Small hooks | 15 / 19 |
| `webapp/src/app/globals.css` | Modify | `.hljs-*` → token mapping | 13 |
| `webapp/src/components/chat/MarkdownContent.tsx`, `CodeBlock.tsx` | Create | Markdown rendering | 13 |
| `webapp/src/components/chat/ModelSelect.tsx`, `Composer.tsx` | Create | Model picker + input | 14 |
| `webapp/src/components/chat/TopicItem.tsx`, `TopicSidebar.tsx` | Create | Sidebar | 15 |
| `webapp/src/components/chat/ChatShell.tsx`, `ChatLayoutClient.tsx`, `src/app/(main)/chat/layout.tsx` | Create | Two-column shell + mobile drawer | 16 |
| `webapp/src/components/chat/NewChat.tsx`, `src/app/(main)/chat/page.tsx` | Create | Empty state / first send | 17 |
| `webapp/src/components/chat/RatingButtons.tsx`, `MessageBubble.tsx`, `ChatGuestBanner.tsx` | Create | Message UI | 18 |
| `webapp/src/components/chat/MessageList.tsx`, `TopicHeader.tsx`, `ChatWindow.tsx`, `src/app/(main)/chat/[topicId]/page.tsx` | Create | Chat window + route | 19 |
| `webapp/STYLE.md` | Modify | One-paragraph note for chat surfaces (optional, Task 20) | 20 |

Test files sit next to their module (`*.test.ts`; vitest `include: src/**/*.test.{ts,tsx}`).

---

## Task 0 (setup, no commit): baseline

- [ ] **Step 1: Confirm worktree and baseline**

```bash
cd /Users/vmelnichenko/personal/overflow-phase2 && git status -sb | head -1
cd webapp && npm ci && npx vitest run && npx tsc --noEmit && npm run lint && npm run lint:design
```
Expected: branch `feature/chat-phase-2-webapp-chat-ui`; all existing tests pass; `tsc`, `lint`, `lint:design` exit 0. If any baseline command fails, stop and report — do not start the plan on a red baseline.

---

### Task 1: ChatService `GET /chats/topics/{id}`  — **Model: Sonnet**

**Files:**
- Create: `Overflow.ChatService/Features/Topics/Queries/GetTopic.cs`
- Modify: `Overflow.ChatService/Controllers/TopicsController.cs`
- Test: `tests/Overflow.ChatService.Tests/Integration/GetTopicTests.cs`

- [ ] **Step 1: Write the failing test**

```csharp
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Features.Topics.Commands;
using Overflow.ChatService.Features.Topics.Queries;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class GetTopicTests(PostgresFixture pg)
{
    private static string NewUser() => $"u-{Guid.NewGuid():N}";
    private readonly FakeModelRegistry _models = new(new FakeChatClient());

    private async Task<TopicDto> Create(string user)
    {
        await using var db = pg.CreateDbContext();
        var result = await new CreateTopicHandler(db, _models, new FakePublisher(), TimeProvider.System)
            .Handle(new CreateTopicCommand(user, null), default);
        return result.Value;
    }

    [DockerFact]
    public async Task Get_ReturnsOwnTopic()
    {
        var user = NewUser();
        var topic = await Create(user);

        await using var db = pg.CreateDbContext();
        var result = await new GetTopicHandler(db).Handle(new GetTopicQuery(user, topic.Id), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(topic.Id, result.Value.Id);
        Assert.Equal(topic.DefaultModelId, result.Value.DefaultModelId);
    }

    [DockerFact]
    public async Task Get_ForeignTopic_IsNotFound()
    {
        var topic = await Create(NewUser());

        await using var db = pg.CreateDbContext();
        var result = await new GetTopicHandler(db).Handle(new GetTopicQuery(NewUser(), topic.Id), default);

        Assert.Equal(DomainErrors.TopicNotFound, result.Error);
    }
}
```

- [ ] **Step 2: Run it to verify it fails**

Run: `dotnet test tests/Overflow.ChatService.Tests --filter FullyQualifiedName~GetTopicTests`
Expected: build FAIL — `error CS0246: The type or namespace name 'GetTopicHandler' could not be found`.

- [ ] **Step 3: Implement the query**

`Overflow.ChatService/Features/Topics/Queries/GetTopic.cs`:

```csharp
using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.DTOs;

namespace Overflow.ChatService.Features.Topics.Queries;

public record GetTopicQuery(string UserId, Guid TopicId) : IQuery<Result<TopicDto, ChatError>>;

public class GetTopicHandler(ChatDbContext db) : IRequestHandler<GetTopicQuery, Result<TopicDto, ChatError>>
{
    public async Task<Result<TopicDto, ChatError>> Handle(GetTopicQuery request, CancellationToken cancellationToken)
    {
        var topic = await db.Topics.AsNoTracking().FirstOrDefaultAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (topic is null)
        {
            return DomainErrors.TopicNotFound;
        }

        return TopicDto.From(topic);
    }
}
```

In `TopicsController.cs`, add this action directly above `Create`:

```csharp
    [HttpGet("{topicId:guid}")]
    public async Task<IResult> Get(Guid topicId, CancellationToken ct)
    {
        var result = await sender.Send(new GetTopicQuery(User.GetRequiredUserId(), topicId), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }
```

- [ ] **Step 4: Run tests and build**

Run: `dotnet build Overflow.ChatService && dotnet test tests/Overflow.ChatService.Tests --filter FullyQualifiedName~GetTopicTests`
Expected: build succeeded; `Passed: 2` (or `Skipped: 2` with "Docker is not available" — then **flag it in the report**, do not claim the tests passed).

- [ ] **Step 5: Commit**

```bash
git add Overflow.ChatService/Features/Topics/Queries/GetTopic.cs Overflow.ChatService/Controllers/TopicsController.cs tests/Overflow.ChatService.Tests/Integration/GetTopicTests.cs
git commit -m "feat(chat): add GET /chats/topics/{id}"
```

---

### Task 2: Install markdown dependencies  — **Model: Haiku**

**Files:** Modify `webapp/package.json`, `webapp/package-lock.json`.

- [ ] **Step 1: Install**

```bash
cd /Users/vmelnichenko/personal/overflow-phase2/webapp && npm install react-markdown remark-gfm rehype-highlight
```
Expected: `added N packages`, no `ERESOLVE` error. (If peer-dependency errors mention React 19.3, retry with `--legacy-peer-deps` and report it.)

- [ ] **Step 2: Verify**

Run: `npm ls react-markdown remark-gfm rehype-highlight && npx tsc --noEmit`
Expected: three packages listed at the top level; `tsc` exit 0.

- [ ] **Step 3: Commit**

```bash
git add package.json package-lock.json
git commit -m "chore(webapp): add react-markdown, remark-gfm, rehype-highlight"
```

---

### Task 3: Types and zod schemas  — **Model: Sonnet**

**Files:**
- Create: `webapp/src/lib/types/chat.ts`
- Create: `webapp/src/lib/schemas/chat.ts`
- Test: `webapp/src/lib/schemas/chat.test.ts`

- [ ] **Step 1: Write the failing test**

`webapp/src/lib/schemas/chat.test.ts`:

```ts
import {describe, expect, it} from "vitest";
import {
    guidSchema, MAX_MESSAGE_CHARS, parseChatStreamEvent, regenerateSchema, renameTopicSchema, sendMessageSchema,
} from "./chat";

const ID = "0199aaaa-bbbb-7ccc-8ddd-eeeeffff0001";

describe("sendMessageSchema", () => {
    it("trims and accepts valid input", () => {
        const r = sendMessageSchema.parse({content: "  hi  ", modelId: "m"});
        expect(r.content).toBe("hi");
    });
    it("rejects empty and too-long content", () => {
        expect(sendMessageSchema.safeParse({content: "   ", modelId: "m"}).success).toBe(false);
        expect(sendMessageSchema.safeParse({content: "x".repeat(MAX_MESSAGE_CHARS + 1), modelId: "m"}).success).toBe(false);
    });
    it("requires a model", () => {
        expect(sendMessageSchema.safeParse({content: "hi", modelId: ""}).success).toBe(false);
    });
});

describe("regenerateSchema / renameTopicSchema / guidSchema", () => {
    it("allows missing or null modelId on regenerate", () => {
        expect(regenerateSchema.safeParse({}).success).toBe(true);
        expect(regenerateSchema.safeParse({modelId: null}).success).toBe(true);
        expect(regenerateSchema.safeParse({modelId: ""}).success).toBe(false);
    });
    it("limits titles to 1..120 chars after trimming", () => {
        expect(renameTopicSchema.parse({title: "  Hello "}).title).toBe("Hello");
        expect(renameTopicSchema.safeParse({title: "  "}).success).toBe(false);
        expect(renameTopicSchema.safeParse({title: "x".repeat(121)}).success).toBe(false);
    });
    it("accepts v7 guids and rejects junk", () => {
        expect(guidSchema.safeParse(ID).success).toBe(true);
        expect(guidSchema.safeParse("../etc/passwd").success).toBe(false);
    });
});

describe("parseChatStreamEvent", () => {
    it("parses start", () => {
        const e = parseChatStreamEvent("start", JSON.stringify({userMessageId: ID, assistantMessageId: ID, modelId: "m"}));
        expect(e).toEqual({type: "start", userMessageId: ID, assistantMessageId: ID, modelId: "m"});
    });
    it("parses delta", () => {
        expect(parseChatStreamEvent("delta", '{"text":"Hel"}')).toEqual({type: "delta", text: "Hel"});
    });
    it("parses done and normalises a missing ttft to null", () => {
        const e = parseChatStreamEvent("done", '{"usage":{"promptTokens":3,"completionTokens":5,"estimated":false},"latencyMs":120}');
        expect(e).toEqual({type: "done", usage: {promptTokens: 3, completionTokens: 5, estimated: false}, latencyMs: 120, ttftMs: null});
    });
    it("parses error", () => {
        expect(parseChatStreamEvent("error", '{"code":"provider_error","message":"boom"}'))
            .toEqual({type: "error", code: "provider_error", message: "boom"});
    });
    it("returns null for unknown events, bad JSON and bad shapes", () => {
        expect(parseChatStreamEvent("ping", "{}")).toBeNull();
        expect(parseChatStreamEvent("delta", "not json")).toBeNull();
        expect(parseChatStreamEvent("delta", '{"text":5}')).toBeNull();
    });
});
```

- [ ] **Step 2: Run it to verify it fails**

Run (from `webapp/`): `npx vitest run src/lib/schemas/chat.test.ts`
Expected: FAIL — `Failed to resolve import "./chat"`.

- [ ] **Step 3: Implement**

`webapp/src/lib/types/chat.ts`:

```ts
export type ChatMessageRole = "user" | "assistant" | "system";
export type ChatMessageStatus = "completed" | "stopped" | "failed";
export type ChatRating = "up" | "down";

export type ChatModel = {
    id: string;
    displayName: string;
    provider: string;
    contextWindow: number;
    isDefault: boolean;
};

export type ChatTopic = {
    id: string;
    title: string;
    isPinned: boolean;
    defaultModelId: string;
    updatedAt: string;
};

export type ChatTopicList = {
    pinned: ChatTopic[];
    items: ChatTopic[];
    nextCursor: string | null;
};

export type ChatMessage = {
    id: string;
    role: ChatMessageRole;
    content: string;
    modelId: string | null;
    status: ChatMessageStatus;
    rating: ChatRating | null;
    parentMessageId: string | null;
    promptTokens: number | null;
    completionTokens: number | null;
    createdAt: string;
};
```

`webapp/src/lib/schemas/chat.ts`:

```ts
import {z} from "zod";

export const MAX_MESSAGE_CHARS = 16_000;
export const MAX_TITLE_CHARS = 120;

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
export const guidSchema = z.string().regex(GUID, "Invalid id");

// ── Requests ──────────────────────────────────────────────────────────────
export const sendMessageSchema = z.object({
    content: z.string().trim()
        .min(1, "Message cannot be empty")
        .max(MAX_MESSAGE_CHARS, `Message is too long (max ${MAX_MESSAGE_CHARS} characters)`),
    modelId: z.string().min(1, "Choose a model"),
});
export type SendMessageInput = z.infer<typeof sendMessageSchema>;

export const regenerateSchema = z.object({
    modelId: z.string().min(1).nullish(),
});
export type RegenerateInput = z.infer<typeof regenerateSchema>;

export const renameTopicSchema = z.object({
    title: z.string().trim().min(1, "Title cannot be empty").max(MAX_TITLE_CHARS, `Title is too long (max ${MAX_TITLE_CHARS})`),
});

// ── SSE events (spec §3.3) ────────────────────────────────────────────────
const startData = z.object({userMessageId: guidSchema, assistantMessageId: guidSchema, modelId: z.string()});
const deltaData = z.object({text: z.string()});
const doneData = z.object({
    usage: z.object({promptTokens: z.number(), completionTokens: z.number(), estimated: z.boolean()}),
    latencyMs: z.number(),
    ttftMs: z.number().nullish(),
});
const errorData = z.object({code: z.string(), message: z.string()});

export type ChatStreamEvent =
    | {type: "start"; userMessageId: string; assistantMessageId: string; modelId: string}
    | {type: "delta"; text: string}
    | {type: "done"; usage: {promptTokens: number; completionTokens: number; estimated: boolean}; latencyMs: number; ttftMs: number | null}
    | {type: "error"; code: string; message: string};

/** Validates one SSE frame; unknown events, malformed JSON and wrong shapes return `null`. */
export function parseChatStreamEvent(event: string, data: string): ChatStreamEvent | null {
    let json: unknown;
    try {
        json = JSON.parse(data);
    } catch {
        return null;
    }

    switch (event) {
        case "start": {
            const r = startData.safeParse(json);
            return r.success ? {type: "start", ...r.data} : null;
        }
        case "delta": {
            const r = deltaData.safeParse(json);
            return r.success ? {type: "delta", text: r.data.text} : null;
        }
        case "done": {
            const r = doneData.safeParse(json);
            return r.success
                ? {type: "done", usage: r.data.usage, latencyMs: r.data.latencyMs, ttftMs: r.data.ttftMs ?? null}
                : null;
        }
        case "error": {
            const r = errorData.safeParse(json);
            return r.success ? {type: "error", ...r.data} : null;
        }
        default:
            return null;
    }
}
```

- [ ] **Step 4: Run to verify pass**

Run: `npx vitest run src/lib/schemas/chat.test.ts && npx tsc --noEmit`
Expected: `Tests 11 passed`; `tsc` exit 0.

- [ ] **Step 5: Commit**

```bash
git add src/lib/types/chat.ts src/lib/schemas/chat.ts src/lib/schemas/chat.test.ts
git commit -m "feat(webapp): add chat types and zod schemas"
```

---

### Task 4: SSE parser  — **Model: Sonnet**

**Files:**
- Create: `webapp/src/lib/chat/sse.ts`
- Test: `webapp/src/lib/chat/sse.test.ts`

- [ ] **Step 1: Write the failing test**

```ts
import {describe, expect, it} from "vitest";
import {readSseFrames, SseParser} from "./sse";

function bodyOf(chunks: string[]): ReadableStream<Uint8Array> {
    const enc = new TextEncoder();
    return new ReadableStream({
        start(c) {
            for (const chunk of chunks) c.enqueue(enc.encode(chunk));
            c.close();
        },
    });
}

describe("SseParser", () => {
    it("parses a complete frame", () => {
        const p = new SseParser();
        expect(p.feed('event: delta\ndata: {"text":"a"}\n\n')).toEqual([{event: "delta", data: '{"text":"a"}'}]);
    });

    it("handles frames split across chunks at arbitrary points", () => {
        const p = new SseParser();
        const out = [
            ...p.feed("event: del"),
            ...p.feed('ta\ndata: {"te'),
            ...p.feed('xt":"a"}\n'),
            ...p.feed("\nevent: done\ndata: {}\n\n"),
        ];
        expect(out).toEqual([
            {event: "delta", data: '{"text":"a"}'},
            {event: "done", data: "{}"},
        ]);
    });

    it("supports CRLF, comments, multi-line data and the default event name", () => {
        const p = new SseParser();
        expect(p.feed(": keep-alive\r\ndata: one\r\ndata: two\r\n\r\n")).toEqual([{event: "message", data: "one\ntwo"}]);
    });

    it("does not emit a frame without data or without the terminating blank line", () => {
        const p = new SseParser();
        expect(p.feed("event: delta\n\n")).toEqual([]);
        expect(p.feed("event: delta\ndata: x\n")).toEqual([]);
    });

    it("strips only one leading space from values", () => {
        const p = new SseParser();
        expect(p.feed("data:  two spaces\n\n")).toEqual([{event: "message", data: " two spaces"}]);
    });
});

describe("readSseFrames", () => {
    it("decodes multi-byte characters split across chunks", async () => {
        const bytes = new TextEncoder().encode('event: delta\ndata: {"text":"héllo"}\n\n');
        const cut = bytes.indexOf(0xc3) + 1; // split inside "é"
        const body = new ReadableStream<Uint8Array>({
            start(c) {
                c.enqueue(bytes.slice(0, cut));
                c.enqueue(bytes.slice(cut));
                c.close();
            },
        });
        const frames = [];
        for await (const f of readSseFrames(body)) frames.push(f);
        expect(frames).toEqual([{event: "delta", data: '{"text":"héllo"}'}]);
    });

    it("yields frames from a stream", async () => {
        const frames = [];
        for await (const f of readSseFrames(bodyOf(["event: start\ndata: {}\n\n", "event: done\ndata: {}\n\n"]))) frames.push(f.event);
        expect(frames).toEqual(["start", "done"]);
    });
});
```

- [ ] **Step 2: Run to verify it fails**

Run: `npx vitest run src/lib/chat/sse.test.ts`
Expected: FAIL — `Failed to resolve import "./sse"`.

- [ ] **Step 3: Implement**

`webapp/src/lib/chat/sse.ts`:

```ts
export type SseFrame = {event: string; data: string};

/**
 * Incremental Server-Sent-Events parser (the subset ChatService emits: `event:` + `data:` + blank line).
 * Line endings: LF or CRLF. Incomplete trailing frames are never emitted.
 */
export class SseParser {
    private buffer = "";
    private event = "";
    private data: string[] = [];

    feed(chunk: string): SseFrame[] {
        this.buffer += chunk;
        const frames: SseFrame[] = [];
        let newline: number;
        while ((newline = this.buffer.indexOf("\n")) >= 0) {
            let line = this.buffer.slice(0, newline);
            this.buffer = this.buffer.slice(newline + 1);
            if (line.endsWith("\r")) line = line.slice(0, -1);

            if (line === "") {
                if (this.data.length > 0) frames.push({event: this.event || "message", data: this.data.join("\n")});
                this.event = "";
                this.data = [];
                continue;
            }
            if (line.startsWith(":")) continue;

            const colon = line.indexOf(":");
            const field = colon < 0 ? line : line.slice(0, colon);
            let value = colon < 0 ? "" : line.slice(colon + 1);
            if (value.startsWith(" ")) value = value.slice(1);

            if (field === "event") this.event = value;
            else if (field === "data") this.data.push(value);
        }
        return frames;
    }
}

/** Reads an SSE response body to the end, yielding parsed frames. Always releases the reader. */
export async function* readSseFrames(body: ReadableStream<Uint8Array>): AsyncGenerator<SseFrame> {
    const reader = body.getReader();
    const decoder = new TextDecoder();
    const parser = new SseParser();
    try {
        while (true) {
            const {done, value} = await reader.read();
            if (done) break;
            yield* parser.feed(decoder.decode(value, {stream: true}));
        }
        yield* parser.feed(decoder.decode());
    } finally {
        await reader.cancel().catch(() => undefined);
        reader.releaseLock();
    }
}
```

- [ ] **Step 4: Run to verify pass**

Run: `npx vitest run src/lib/chat/sse.test.ts && npx tsc --noEmit`
Expected: `Tests 7 passed`; `tsc` exit 0.

- [ ] **Step 5: Commit**

```bash
git add src/lib/chat/sse.ts src/lib/chat/sse.test.ts
git commit -m "feat(webapp): add SSE stream parser"
```

---

### Task 5: Error mapping  — **Model: Sonnet**

**Files:**
- Create: `webapp/src/lib/chat/errors.ts`
- Test: `webapp/src/lib/chat/errors.test.ts`

- [ ] **Step 1: Write the failing test**

```ts
import {describe, expect, it} from "vitest";
import {formatRetryAfter, mapChatError, mapStreamError, parseRetryAfter} from "./errors";

describe("parseRetryAfter / formatRetryAfter", () => {
    it("parses integer seconds and ignores junk", () => {
        expect(parseRetryAfter("12")).toBe(12);
        expect(parseRetryAfter("0")).toBe(1);
        expect(parseRetryAfter("soon")).toBeUndefined();
        expect(parseRetryAfter(null)).toBeUndefined();
    });
    it("formats seconds, minutes and hours", () => {
        expect(formatRetryAfter(1)).toBe("1 second");
        expect(formatRetryAfter(45)).toBe("45 seconds");
        expect(formatRetryAfter(61)).toBe("2 minutes");
        expect(formatRetryAfter(7200)).toBe("2 hours");
    });
});

describe("mapChatError", () => {
    it("maps 403 to a guest/upgrade error", () => {
        const e = mapChatError({status: 403});
        expect(e.kind).toBe("guest");
    });
    it("maps 409 to busy", () => {
        const e = mapChatError({status: 409, body: {code: "generation_in_progress", message: "x"}});
        expect(e.kind).toBe("busy");
        expect(e.code).toBe("generation_in_progress");
    });
    it("maps 429 with Retry-After", () => {
        const e = mapChatError({status: 429, body: {code: "rate_limited"}, retryAfter: "30"});
        expect(e.kind).toBe("rateLimited");
        expect(e.retryAfterSeconds).toBe(30);
        expect(e.description).toContain("30 seconds");
    });
    it("maps 429 without Retry-After", () => {
        expect(mapChatError({status: 429}).description).toBe("You have sent too many messages. Try again later.");
    });
    it("maps 404, 401, 400 (using the server message) and 5xx", () => {
        expect(mapChatError({status: 404}).kind).toBe("notFound");
        expect(mapChatError({status: 401}).kind).toBe("unauthenticated");
        const v = mapChatError({status: 400, body: {code: "content_too_long", message: "Message is too long."}});
        expect(v).toMatchObject({kind: "validation", description: "Message is too long.", code: "content_too_long"});
        expect(mapChatError({status: 502}).kind).toBe("server");
    });
    it("maps a missing status to a network error", () => {
        expect(mapChatError({}).kind).toBe("network");
    });
});

describe("mapStreamError", () => {
    it("wraps mid-stream error events", () => {
        expect(mapStreamError("provider_error", "boom")).toMatchObject({kind: "server", description: "boom", code: "provider_error"});
        expect(mapStreamError("x", "").description).toBe("The model stopped responding. You can retry.");
    });
});
```

- [ ] **Step 2: Run to verify it fails**

Run: `npx vitest run src/lib/chat/errors.test.ts`
Expected: FAIL — `Failed to resolve import "./errors"`.

- [ ] **Step 3: Implement**

`webapp/src/lib/chat/errors.ts`:

```ts
export type ChatErrorKind =
    | "guest" | "unauthenticated" | "notFound" | "busy" | "rateLimited" | "validation" | "network" | "server";

export type ChatErrorInfo = {
    kind: ChatErrorKind;
    title: string;
    description: string;
    status?: number;
    code?: string;
    retryAfterSeconds?: number;
};

export function parseRetryAfter(value: string | null | undefined): number | undefined {
    if (!value) return undefined;
    const n = Number.parseInt(value, 10);
    return Number.isFinite(n) ? Math.max(1, n) : undefined;
}

const plural = (n: number, unit: string) => `${n} ${unit}${n === 1 ? "" : "s"}`;

export function formatRetryAfter(seconds: number): string {
    if (seconds < 60) return plural(Math.max(1, Math.ceil(seconds)), "second");
    if (seconds < 3600) return plural(Math.ceil(seconds / 60), "minute");
    return plural(Math.ceil(seconds / 3600), "hour");
}

function bodyField(body: unknown, field: "code" | "message"): string | undefined {
    if (typeof body === "object" && body !== null && field in body) {
        const v = (body as Record<string, unknown>)[field];
        return typeof v === "string" && v.length > 0 ? v : undefined;
    }
    return undefined;
}

/** Maps a failed pre-stream HTTP response (or a missing status = network failure) to UI-ready copy. */
export function mapChatError(input: {status?: number; body?: unknown; retryAfter?: string | null}): ChatErrorInfo {
    const {status, body} = input;
    const code = bodyField(body, "code");
    const base = {status, code};

    if (status === undefined) {
        return {kind: "network", title: "Connection problem",
            description: "Could not reach the server. Check your connection and try again."};
    }
    if (status === 401) {
        return {...base, kind: "unauthenticated", title: "Session expired", description: "Sign in again to continue."};
    }
    if (status === 403) {
        return {...base, kind: "guest", title: "Full account required",
            description: "Chat is available to registered users. Upgrade your guest account to continue."};
    }
    if (status === 404) {
        return {...base, kind: "notFound", title: "Not found", description: "This chat or message no longer exists."};
    }
    if (status === 409) {
        return {...base, kind: "busy", title: "Reply in progress",
            description: "Wait for the current reply to finish, then try again."};
    }
    if (status === 429) {
        const retryAfterSeconds = parseRetryAfter(input.retryAfter);
        return {...base, kind: "rateLimited", title: "Slow down", retryAfterSeconds,
            description: retryAfterSeconds
                ? `You have sent too many messages. Try again in ${formatRetryAfter(retryAfterSeconds)}.`
                : "You have sent too many messages. Try again later."};
    }
    if (status === 400) {
        return {...base, kind: "validation", title: "Invalid request",
            description: bodyField(body, "message") ?? "Check your message and try again."};
    }
    return {...base, kind: "server", title: "Something went wrong",
        description: "The chat service had a problem. Please try again in a moment."};
}

/** Maps an in-stream `error` SSE event. */
export function mapStreamError(code: string, message: string): ChatErrorInfo {
    return {kind: "server", title: "Reply interrupted", code,
        description: message.trim() || "The model stopped responding. You can retry."};
}
```

- [ ] **Step 4: Run to verify pass**

Run: `npx vitest run src/lib/chat/errors.test.ts && npx tsc --noEmit`
Expected: `Tests 9 passed`; `tsc` exit 0.

- [ ] **Step 5: Commit**

```bash
git add src/lib/chat/errors.ts src/lib/chat/errors.test.ts
git commit -m "feat(webapp): map chat HTTP and stream errors to UI copy"
```

---

### Task 6: Stream client (`streamChat`)  — **Model: Sonnet**

**Files:**
- Create: `webapp/src/lib/chat/stream-client.ts`
- Test: `webapp/src/lib/chat/stream-client.test.ts`

- [ ] **Step 1: Write the failing test**

```ts
import {describe, expect, it} from "vitest";
import {ChatRequestError, isAbortError, streamChat} from "./stream-client";

const ID = "0199aaaa-bbbb-7ccc-8ddd-eeeeffff0001";

function sseResponse(chunks: string[], init: ResponseInit = {status: 200}): Response {
    const enc = new TextEncoder();
    const body = new ReadableStream<Uint8Array>({
        start(c) {
            for (const chunk of chunks) c.enqueue(enc.encode(chunk));
            c.close();
        },
    });
    return new Response(body, {...init, headers: {"Content-Type": "text/event-stream", ...(init.headers ?? {})}});
}

async function collect(gen: AsyncGenerator<unknown>) {
    const out: unknown[] = [];
    for await (const e of gen) out.push(e);
    return out;
}

describe("streamChat", () => {
    it("yields validated events, tolerating split chunks and unknown events", async () => {
        const fetchFn = async () => sseResponse([
            `event: start\ndata: {"userMessageId":"${ID}","assistantMessageId":"${ID}","modelId":"m"}\n\nevent: del`,
            'ta\ndata: {"text":"Hi"}\n\nevent: ping\ndata: {}\n\n',
            'event: done\ndata: {"usage":{"promptTokens":1,"completionTokens":2,"estimated":true},"latencyMs":5,"ttftMs":2}\n\n',
        ]);
        const events = await collect(streamChat({url: "/api/chat/x/stream", body: {}, fetchFn}));
        expect(events.map(e => (e as {type: string}).type)).toEqual(["start", "delta", "done"]);
    });

    it("throws ChatRequestError with a mapped error for non-2xx responses", async () => {
        const fetchFn = async () => new Response(JSON.stringify({code: "rate_limited", message: "x"}), {
            status: 429, headers: {"Content-Type": "application/json", "Retry-After": "12"},
        });
        const err = await collect(streamChat({url: "/u", body: {}, fetchFn})).catch(e => e);
        expect(err).toBeInstanceOf(ChatRequestError);
        expect((err as ChatRequestError).info).toMatchObject({kind: "rateLimited", retryAfterSeconds: 12});
    });

    it("maps a 403 with an empty body to a guest error", async () => {
        const fetchFn = async () => new Response(null, {status: 403});
        const err = await collect(streamChat({url: "/u", body: {}, fetchFn})).catch(e => e);
        expect((err as ChatRequestError).info.kind).toBe("guest");
    });

    it("wraps fetch network failures as a network ChatRequestError", async () => {
        const fetchFn = async () => { throw new TypeError("Failed to fetch"); };
        const err = await collect(streamChat({url: "/u", body: {}, fetchFn})).catch(e => e);
        expect(err).toBeInstanceOf(ChatRequestError);
        expect((err as ChatRequestError).info.kind).toBe("network");
    });

    it("rethrows aborts untouched", async () => {
        const fetchFn = async () => { throw new DOMException("aborted", "AbortError"); };
        const err = await collect(streamChat({url: "/u", body: {}, fetchFn})).catch(e => e);
        expect(isAbortError(err)).toBe(true);
        expect(err).not.toBeInstanceOf(ChatRequestError);
    });

    it("sends a JSON POST with the abort signal", async () => {
        let seen: RequestInit | undefined;
        const controller = new AbortController();
        const fetchFn = async (_u: RequestInfo | URL, init?: RequestInit) => { seen = init; return sseResponse([]); };
        await collect(streamChat({url: "/u", body: {content: "hi"}, signal: controller.signal, fetchFn}));
        expect(seen?.method).toBe("POST");
        expect(seen?.body).toBe('{"content":"hi"}');
        expect(seen?.signal).toBe(controller.signal);
    });
});
```

- [ ] **Step 2: Run to verify it fails**

Run: `npx vitest run src/lib/chat/stream-client.test.ts`
Expected: FAIL — `Failed to resolve import "./stream-client"`.

- [ ] **Step 3: Implement**

`webapp/src/lib/chat/stream-client.ts`:

```ts
import {parseChatStreamEvent, type ChatStreamEvent} from "@/lib/schemas/chat";
import {mapChatError, type ChatErrorInfo} from "@/lib/chat/errors";
import {readSseFrames} from "@/lib/chat/sse";

/** Thrown only for failures *before* the stream starts (HTTP error or network failure). */
export class ChatRequestError extends Error {
    constructor(readonly info: ChatErrorInfo) {
        super(info.description);
        this.name = "ChatRequestError";
    }
}

export function isAbortError(e: unknown): boolean {
    return typeof e === "object" && e !== null && (e as {name?: string}).name === "AbortError";
}

export type StreamChatOptions = {
    url: string;
    body: unknown;
    signal?: AbortSignal;
    fetchFn?: typeof fetch;
};

/**
 * POSTs to a chat SSE endpoint and yields validated events.
 * - Pre-stream failures throw `ChatRequestError`.
 * - Aborts rethrow the original `AbortError`.
 * - Mid-stream network drops propagate the underlying error (the caller treats a non-abort,
 *   non-ChatRequestError throw — or a stream ending without `done`/`error` — as "interrupted").
 */
export async function* streamChat({url, body, signal, fetchFn = fetch}: StreamChatOptions): AsyncGenerator<ChatStreamEvent> {
    let response: Response;
    try {
        response = await fetchFn(url, {
            method: "POST",
            headers: {"Content-Type": "application/json", Accept: "text/event-stream"},
            body: JSON.stringify(body),
            signal,
            cache: "no-store",
        });
    } catch (e) {
        if (isAbortError(e)) throw e;
        throw new ChatRequestError(mapChatError({}));
    }

    if (!response.ok) {
        const parsed: unknown = await response.json().catch(() => undefined);
        throw new ChatRequestError(mapChatError({
            status: response.status,
            body: parsed,
            retryAfter: response.headers.get("Retry-After"),
        }));
    }
    if (!response.body) throw new ChatRequestError(mapChatError({}));

    for await (const frame of readSseFrames(response.body)) {
        const event = parseChatStreamEvent(frame.event, frame.data);
        if (event) yield event;
    }
}
```

- [ ] **Step 4: Run to verify pass**

Run: `npx vitest run src/lib/chat/stream-client.test.ts && npx tsc --noEmit`
Expected: `Tests 6 passed`; `tsc` exit 0.

- [ ] **Step 5: Commit**

```bash
git add src/lib/chat/stream-client.ts src/lib/chat/stream-client.test.ts
git commit -m "feat(webapp): add streamChat SSE client"
```

---

### Task 7: Stream reducer and `useChatStore`  — **Model: Sonnet**

**Files:**
- Create: `webapp/src/lib/chat/streamReducer.ts`
- Create: `webapp/src/lib/hooks/useChatStore.ts`
- Test: `webapp/src/lib/chat/streamReducer.test.ts`

- [ ] **Step 1: Write the failing test**

```ts
import {beforeEach, describe, expect, it} from "vitest";
import {initialStreamState, streamReducer, type StreamState} from "./streamReducer";
import {useChatStore} from "@/lib/hooks/useChatStore";
import type {ChatErrorInfo} from "./errors";

const ID_U = "0199aaaa-bbbb-7ccc-8ddd-eeeeffff0001";
const ID_A = "0199aaaa-bbbb-7ccc-8ddd-eeeeffff0002";
const err: ChatErrorInfo = {kind: "server", title: "t", description: "d"};

function begun(): StreamState {
    return streamReducer(initialStreamState, {
        type: "begin", streamId: "s1", topicId: "t1", userText: "hello", modelId: "m", regenerateOf: null,
    });
}

describe("streamReducer", () => {
    it("begin enters streaming with an empty draft waiting for the first delta", () => {
        const s = begun();
        expect(s).toMatchObject({status: "streaming", draftActive: true, waitingFirstDelta: true, text: "", userText: "hello", topicId: "t1"});
    });

    it("start records ids; delta appends text and clears the loading flag", () => {
        let s = begun();
        s = streamReducer(s, {type: "start", streamId: "s1", userMessageId: ID_U, assistantMessageId: ID_A, modelId: "m"});
        s = streamReducer(s, {type: "delta", streamId: "s1", text: "Hel"});
        s = streamReducer(s, {type: "delta", streamId: "s1", text: "lo"});
        expect(s).toMatchObject({userMessageId: ID_U, assistantMessageId: ID_A, text: "Hello", waitingFirstDelta: false});
    });

    it("done goes idle but keeps the draft visible until reset", () => {
        const s = streamReducer(begun(), {type: "done", streamId: "s1"});
        expect(s).toMatchObject({status: "idle", draftActive: true, outcome: "done"});
        expect(streamReducer(s, {type: "reset"})).toEqual(initialStreamState);
    });

    it("stopped keeps partial text", () => {
        let s = streamReducer(begun(), {type: "delta", streamId: "s1", text: "par"});
        s = streamReducer(s, {type: "stopped", streamId: "s1"});
        expect(s).toMatchObject({status: "idle", outcome: "stopped", text: "par", draftActive: true});
    });

    it("interrupted keeps partial text and the error", () => {
        let s = streamReducer(begun(), {type: "delta", streamId: "s1", text: "par"});
        s = streamReducer(s, {type: "interrupted", streamId: "s1", error: err});
        expect(s).toMatchObject({status: "error", outcome: "interrupted", text: "par", error: err, draftActive: true});
    });

    it("startFailed hides the draft and records the error", () => {
        const s = streamReducer(begun(), {type: "startFailed", streamId: "s1", error: err});
        expect(s).toMatchObject({status: "error", draftActive: false, error: err});
    });

    it("ignores actions from a stale stream", () => {
        const s = begun();
        expect(streamReducer(s, {type: "delta", streamId: "OLD", text: "x"})).toBe(s);
        expect(streamReducer(s, {type: "stopped", streamId: "OLD"})).toBe(s);
    });

    it("begin for a regenerate remembers the target user message", () => {
        const s = streamReducer(initialStreamState, {
            type: "begin", streamId: "s2", topicId: "t1", userText: "", modelId: "m", regenerateOf: ID_U,
        });
        expect(s.regenerateOf).toBe(ID_U);
    });
});

describe("useChatStore", () => {
    beforeEach(() => {
        useChatStore.setState({...initialStreamState, pendingStart: null});
    });

    it("dispatch applies the reducer", () => {
        useChatStore.getState().dispatch({type: "begin", streamId: "s", topicId: "t", userText: "q", modelId: "m", regenerateOf: null});
        expect(useChatStore.getState().status).toBe("streaming");
    });

    it("takePendingStart returns the queued start once, and only for the matching topic", () => {
        const store = useChatStore.getState();
        store.queueStart({topicId: "t1", content: "hi", modelId: "m"});
        expect(useChatStore.getState().takePendingStart("other")).toBeNull();
        expect(useChatStore.getState().takePendingStart("t1")).toEqual({topicId: "t1", content: "hi", modelId: "m"});
        expect(useChatStore.getState().takePendingStart("t1")).toBeNull();
    });
});
```

- [ ] **Step 2: Run to verify it fails**

Run: `npx vitest run src/lib/chat/streamReducer.test.ts`
Expected: FAIL — `Failed to resolve import "./streamReducer"`.

- [ ] **Step 3: Implement**

`webapp/src/lib/chat/streamReducer.ts`:

```ts
import type {ChatErrorInfo} from "@/lib/chat/errors";

export type StreamStatus = "idle" | "streaming" | "error";
export type StreamOutcome = "none" | "done" | "stopped" | "interrupted";

export type StreamState = {
    /** Identifies the active request; actions from older requests are ignored. */
    streamId: string | null;
    status: StreamStatus;
    /** True while an optimistic user message / assistant draft should be rendered. */
    draftActive: boolean;
    topicId: string | null;
    userText: string;
    /** Set when this stream regenerates the answer to this user message. */
    regenerateOf: string | null;
    userMessageId: string | null;
    assistantMessageId: string | null;
    modelId: string | null;
    text: string;
    waitingFirstDelta: boolean;
    outcome: StreamOutcome;
    error: ChatErrorInfo | null;
};

export const initialStreamState: StreamState = {
    streamId: null,
    status: "idle",
    draftActive: false,
    topicId: null,
    userText: "",
    regenerateOf: null,
    userMessageId: null,
    assistantMessageId: null,
    modelId: null,
    text: "",
    waitingFirstDelta: false,
    outcome: "none",
    error: null,
};

export type StreamAction =
    | {type: "begin"; streamId: string; topicId: string; userText: string; modelId: string; regenerateOf: string | null}
    | {type: "start"; streamId: string; userMessageId: string; assistantMessageId: string; modelId: string}
    | {type: "delta"; streamId: string; text: string}
    | {type: "done"; streamId: string}
    | {type: "stopped"; streamId: string}
    | {type: "interrupted"; streamId: string; error: ChatErrorInfo}
    | {type: "startFailed"; streamId: string; error: ChatErrorInfo}
    | {type: "reset"};

export function streamReducer(state: StreamState, action: StreamAction): StreamState {
    if (action.type === "reset") return initialStreamState;

    if (action.type === "begin") {
        return {
            ...initialStreamState,
            streamId: action.streamId,
            status: "streaming",
            draftActive: true,
            topicId: action.topicId,
            userText: action.userText,
            regenerateOf: action.regenerateOf,
            modelId: action.modelId,
            waitingFirstDelta: true,
        };
    }

    if (action.streamId !== state.streamId) return state;

    switch (action.type) {
        case "start":
            return {...state, userMessageId: action.userMessageId, assistantMessageId: action.assistantMessageId, modelId: action.modelId};
        case "delta":
            return {...state, text: state.text + action.text, waitingFirstDelta: false};
        case "done":
            return {...state, status: "idle", outcome: "done", waitingFirstDelta: false};
        case "stopped":
            return {...state, status: "idle", outcome: "stopped", waitingFirstDelta: false};
        case "interrupted":
            return {...state, status: "error", outcome: "interrupted", waitingFirstDelta: false, error: action.error};
        case "startFailed":
            return {...state, status: "error", draftActive: false, waitingFirstDelta: false, error: action.error};
    }
}
```

`webapp/src/lib/hooks/useChatStore.ts`:

```ts
import {create} from "zustand";
import {initialStreamState, streamReducer, type StreamAction, type StreamState} from "@/lib/chat/streamReducer";

export type PendingStart = {topicId: string; content: string; modelId: string};

type ChatStore = StreamState & {
    /** Set by `/chat` right before navigating to the freshly created topic; consumed by that topic's ChatWindow. */
    pendingStart: PendingStart | null;
    dispatch: (action: StreamAction) => void;
    queueStart: (pending: PendingStart) => void;
    takePendingStart: (topicId: string) => PendingStart | null;
};

export const useChatStore = create<ChatStore>((set, get) => ({
    ...initialStreamState,
    pendingStart: null,
    dispatch: (action) => set((state) => streamReducer(state, action)),
    queueStart: (pending) => set({pendingStart: pending}),
    takePendingStart: (topicId) => {
        const pending = get().pendingStart;
        if (pending && pending.topicId === topicId) {
            set({pendingStart: null});
            return pending;
        }
        return null;
    },
}));
```

- [ ] **Step 4: Run to verify pass**

Run: `npx vitest run src/lib/chat/streamReducer.test.ts && npx tsc --noEmit`
Expected: `Tests 10 passed`; `tsc` exit 0.

- [ ] **Step 5: Commit**

```bash
git add src/lib/chat/streamReducer.ts src/lib/chat/streamReducer.test.ts src/lib/hooks/useChatStore.ts
git commit -m "feat(webapp): add chat stream reducer and zustand store"
```

---

### Task 8: Pure helpers (dates, turns, topic list, model select, scroll)  — **Model: Haiku**

All code is given; copy it verbatim, run the tests.

**Files (all under `webapp/src/lib/chat/`):** `dates.ts`, `turns.ts`, `topic-list.ts`, `model-select.ts`, `scroll.ts`, plus `helpers.test.ts`.

- [ ] **Step 1: Write the failing test** — `webapp/src/lib/chat/helpers.test.ts`

```ts
import {describe, expect, it} from "vitest";
import {parseServerDate} from "./dates";
import {buildTurns, clampVariantIndex} from "./turns";
import {applyDelete, applyPinned, applyRename, groupTopicsByDate} from "./topic-list";
import {resolveModelId} from "./model-select";
import {isNearBottom} from "./scroll";
import type {ChatMessage, ChatModel, ChatTopic} from "@/lib/types/chat";

const msg = (over: Partial<ChatMessage>): ChatMessage => ({
    id: "m", role: "user", content: "", modelId: null, status: "completed", rating: null,
    parentMessageId: null, promptTokens: null, completionTokens: null, createdAt: "2026-12-09T10:00:00Z", ...over,
});
const topic = (id: string, updatedAt: string, over: Partial<ChatTopic> = {}): ChatTopic =>
    ({id, title: id, isPinned: false, defaultModelId: "m", updatedAt, ...over});

describe("parseServerDate", () => {
    it("treats zone-less timestamps as UTC", () => {
        expect(parseServerDate("2026-12-09T10:00:00.123456").toISOString()).toBe("2026-12-09T10:00:00.123Z");
        expect(parseServerDate("2026-12-09T10:00:00Z").toISOString()).toBe("2026-12-09T10:00:00.000Z");
        expect(parseServerDate("2026-12-09T12:00:00+02:00").toISOString()).toBe("2026-12-09T10:00:00.000Z");
    });
});

describe("buildTurns", () => {
    it("groups assistant variants under their user message, in time order", () => {
        const turns = buildTurns([
            msg({id: "a2", role: "assistant", parentMessageId: "u1", createdAt: "2026-12-09T10:00:05Z"}),
            msg({id: "u1", createdAt: "2026-12-09T10:00:00Z"}),
            msg({id: "a1", role: "assistant", parentMessageId: "u1", createdAt: "2026-12-09T10:00:02Z"}),
            msg({id: "u2", createdAt: "2026-12-09T10:01:00Z"}),
            msg({id: "s", role: "system", createdAt: "2026-12-09T09:00:00Z"}),
        ]);
        expect(turns.map(t => t.user.id)).toEqual(["u1", "u2"]);
        expect(turns[0].variants.map(v => v.id)).toEqual(["a1", "a2"]);
        expect(turns[1].variants).toEqual([]);
    });
    it("clampVariantIndex defaults to the latest variant", () => {
        expect(clampVariantIndex(undefined, 3)).toBe(2);
        expect(clampVariantIndex(9, 3)).toBe(2);
        expect(clampVariantIndex(-1, 3)).toBe(0);
        expect(clampVariantIndex(0, 0)).toBe(-1);
    });
});

describe("groupTopicsByDate", () => {
    const now = new Date(2026, 11, 9, 15, 0, 0); // local time
    const at = (d: number, h = 12) => new Date(2026, 11, d, h).toISOString();
    it("buckets into Today / Yesterday / Previous 7 days / Older and drops empty groups", () => {
        const groups = groupTopicsByDate(
            [topic("t", at(9)), topic("y", at(8)), topic("w", at(4)), topic("o", at(1))], now);
        expect(groups.map(g => [g.label, g.topics.map(t => t.id)])).toEqual([
            ["Today", ["t"]], ["Yesterday", ["y"]], ["Previous 7 days", ["w"]], ["Older", ["o"]],
        ]);
        expect(groupTopicsByDate([topic("t", at(9))], now)).toHaveLength(1);
    });
});

describe("local topic list updates", () => {
    const lists = {
        pinned: [topic("p", "2026-12-09T09:00:00Z", {isPinned: true})],
        items: [topic("a", "2026-12-09T08:00:00Z"), topic("b", "2026-12-09T07:00:00Z")],
    };
    it("renames in either list", () => {
        expect(applyRename(lists, "p", "New").pinned[0].title).toBe("New");
        expect(applyRename(lists, "b", "New").items[1].title).toBe("New");
    });
    it("deletes from either list", () => {
        expect(applyDelete(lists, "a").items.map(t => t.id)).toEqual(["b"]);
        expect(applyDelete(lists, "p").pinned).toEqual([]);
    });
    it("pins (prepend to pinned) and unpins (re-insert by updatedAt)", () => {
        const pinned = applyPinned(lists, "b", true);
        expect(pinned.pinned.map(t => t.id)).toEqual(["b", "p"]);
        expect(pinned.pinned[0].isPinned).toBe(true);
        expect(pinned.items.map(t => t.id)).toEqual(["a"]);
        const unpinned = applyPinned(lists, "p", false);
        expect(unpinned.pinned).toEqual([]);
        expect(unpinned.items.map(t => t.id)).toEqual(["p", "a", "b"]);
    });
});

describe("resolveModelId", () => {
    const models: ChatModel[] = [
        {id: "a", displayName: "A", provider: "ollama", contextWindow: 1, isDefault: false},
        {id: "b", displayName: "B", provider: "ollama", contextWindow: 1, isDefault: true},
    ];
    it("prefers topic default, then stored, then server default, then first", () => {
        expect(resolveModelId({models, topicDefaultId: "a", stored: "b"})).toBe("a");
        expect(resolveModelId({models, topicDefaultId: "zzz", stored: "a"})).toBe("a");
        expect(resolveModelId({models, stored: "zzz"})).toBe("b");
        expect(resolveModelId({models: [models[0]]})).toBe("a");
        expect(resolveModelId({models: []})).toBeNull();
    });
});

describe("isNearBottom", () => {
    it("is true within the threshold", () => {
        expect(isNearBottom({scrollHeight: 1000, scrollTop: 520, clientHeight: 400})).toBe(true);
        expect(isNearBottom({scrollHeight: 1000, scrollTop: 100, clientHeight: 400})).toBe(false);
    });
});
```

- [ ] **Step 2: Run to verify it fails**

Run: `npx vitest run src/lib/chat/helpers.test.ts`
Expected: FAIL — `Failed to resolve import "./dates"`.

- [ ] **Step 3: Implement the five modules**

`webapp/src/lib/chat/dates.ts`:

```ts
const HAS_ZONE = /(Z|[+-]\d{2}:?\d{2})$/i;

/** ChatService timestamps are UTC; treat a zone-less ISO string as UTC instead of local time. */
export function parseServerDate(value: string): Date {
    return new Date(HAS_ZONE.test(value) ? value : `${value}Z`);
}
```

`webapp/src/lib/chat/turns.ts`:

```ts
import type {ChatMessage} from "@/lib/types/chat";
import {parseServerDate} from "@/lib/chat/dates";

export type Turn = {user: ChatMessage; variants: ChatMessage[]};

/** Groups the flat history into turns: one user message + all assistant variants answering it. */
export function buildTurns(messages: ChatMessage[]): Turn[] {
    const sorted = messages
        .filter(m => m.role !== "system")
        .sort((a, b) => parseServerDate(a.createdAt).getTime() - parseServerDate(b.createdAt).getTime());

    const turns: Turn[] = [];
    const byUserId = new Map<string, Turn>();
    for (const m of sorted) {
        if (m.role === "user") {
            const turn: Turn = {user: m, variants: []};
            turns.push(turn);
            byUserId.set(m.id, turn);
        } else {
            const turn = (m.parentMessageId ? byUserId.get(m.parentMessageId) : undefined) ?? turns.at(-1);
            turn?.variants.push(m);
        }
    }
    return turns;
}

/** Index of the variant to show: the selected one (clamped) or the latest. `-1` when there are none. */
export function clampVariantIndex(selected: number | undefined, count: number): number {
    if (count === 0) return -1;
    if (selected === undefined) return count - 1;
    return Math.min(Math.max(selected, 0), count - 1);
}
```

`webapp/src/lib/chat/topic-list.ts`:

```ts
import {startOfDay, subDays} from "date-fns";
import type {ChatTopic} from "@/lib/types/chat";
import {parseServerDate} from "@/lib/chat/dates";

export type TopicGroup = {label: string; topics: ChatTopic[]};
export type TopicLists = {pinned: ChatTopic[]; items: ChatTopic[]};

export function groupTopicsByDate(topics: ChatTopic[], now: Date = new Date()): TopicGroup[] {
    const today = startOfDay(now);
    const yesterday = subDays(today, 1);
    const weekAgo = subDays(today, 7);
    const groups: TopicGroup[] = [
        {label: "Today", topics: []},
        {label: "Yesterday", topics: []},
        {label: "Previous 7 days", topics: []},
        {label: "Older", topics: []},
    ];
    for (const t of topics) {
        const d = parseServerDate(t.updatedAt);
        const index = d >= today ? 0 : d >= yesterday ? 1 : d >= weekAgo ? 2 : 3;
        groups[index].topics.push(t);
    }
    return groups.filter(g => g.topics.length > 0);
}

const mapBoth = (l: TopicLists, fn: (t: ChatTopic) => ChatTopic): TopicLists =>
    ({pinned: l.pinned.map(fn), items: l.items.map(fn)});

export const applyRename = (l: TopicLists, id: string, title: string): TopicLists =>
    mapBoth(l, t => (t.id === id ? {...t, title} : t));

export const applyDelete = (l: TopicLists, id: string): TopicLists =>
    ({pinned: l.pinned.filter(t => t.id !== id), items: l.items.filter(t => t.id !== id)});

export function applyPinned(l: TopicLists, id: string, isPinned: boolean): TopicLists {
    const found = [...l.pinned, ...l.items].find(t => t.id === id);
    if (!found) return l;
    const updated = {...found, isPinned};
    const rest = applyDelete(l, id);
    if (isPinned) return {pinned: [updated, ...rest.pinned], items: rest.items};
    const items = [...rest.items, updated].sort(
        (a, b) => parseServerDate(b.updatedAt).getTime() - parseServerDate(a.updatedAt).getTime());
    return {pinned: rest.pinned, items};
}
```

`webapp/src/lib/chat/model-select.ts`:

```ts
import type {ChatModel} from "@/lib/types/chat";

const STORAGE_KEY = "overflow.chat.model";

/** topic default → last used (localStorage) → server default → first model → null. */
export function resolveModelId(input: {models: ChatModel[]; topicDefaultId?: string | null; stored?: string | null}): string | null {
    const {models, topicDefaultId, stored} = input;
    const has = (id?: string | null) => !!id && models.some(m => m.id === id);
    if (has(topicDefaultId)) return topicDefaultId!;
    if (has(stored)) return stored!;
    return models.find(m => m.isDefault)?.id ?? models[0]?.id ?? null;
}

export function readStoredModel(): string | null {
    if (typeof window === "undefined") return null;
    try {
        return window.localStorage.getItem(STORAGE_KEY);
    } catch {
        return null;
    }
}

export function writeStoredModel(id: string): void {
    if (typeof window === "undefined") return;
    try {
        window.localStorage.setItem(STORAGE_KEY, id);
    } catch {
        /* storage unavailable (private mode) — selection just isn't remembered */
    }
}
```

`webapp/src/lib/chat/scroll.ts`:

```ts
export function isNearBottom(
    el: {scrollHeight: number; scrollTop: number; clientHeight: number},
    threshold = 80,
): boolean {
    return el.scrollHeight - el.scrollTop - el.clientHeight <= threshold;
}
```

- [ ] **Step 4: Run to verify pass**

Run: `npx vitest run src/lib/chat/helpers.test.ts && npx tsc --noEmit`
Expected: `Tests 9 passed`; `tsc` exit 0. (Note: `groupTopicsByDate` test builds dates in local time, so it passes in any TZ.)

- [ ] **Step 5: Commit**

```bash
git add src/lib/chat/dates.ts src/lib/chat/turns.ts src/lib/chat/topic-list.ts src/lib/chat/model-select.ts src/lib/chat/scroll.ts src/lib/chat/helpers.test.ts
git commit -m "feat(webapp): add pure chat helpers (turns, topic grouping, model select)"
```

---

### Task 9: `fetchClient` PATCH/allow404 and `chat-actions`  — **Model: Sonnet**

**Files:**
- Modify: `webapp/src/lib/fetchClient.ts`
- Create: `webapp/src/lib/actions/chat-actions.ts`

No unit test (needs the Next/NextAuth runtime); the pure validation it relies on is covered in Task 3. Verification is `tsc` + `lint`.

- [ ] **Step 1: Extend `fetchClient`**

Edit `webapp/src/lib/fetchClient.ts`:

1. Change the signature (method union and options type):

```ts
export async function fetchClient<T>(
    url: string,
    method: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE',
    options: Omit<RequestInit, 'body'> & {body?: unknown; allow404?: boolean} = {}
): Promise<FetchResponse<T>> {
    const {body, allow404, ...rest} = options;
```

2. Replace `if (response.status === 404) return notFound();` with:

```ts
        if (response.status === 404 && !allow404) return notFound();
```

(`allow404` lets mutations on a vanished topic return `{error: {status: 404}}` instead of rendering the not-found page.)

- [ ] **Step 2: Create the server actions**

`webapp/src/lib/actions/chat-actions.ts`:

```ts
'use server';

import {revalidatePath} from "next/cache";
import {fetchClient} from "@/lib/fetchClient";
import type {FetchResponse} from "@/lib/types";
import type {ChatMessage, ChatModel, ChatRating, ChatTopic, ChatTopicList} from "@/lib/types/chat";
import {guidSchema, renameTopicSchema} from "@/lib/schemas/chat";

const invalid = (message: string): FetchResponse<never> => ({data: null, error: {message, status: 400}});
const refreshChatLayout = () => revalidatePath('/chat', 'layout');

export async function listModels() {
    return fetchClient<ChatModel[]>('/chats/models', 'GET');
}

export async function listTopics(params: {q?: string; cursor?: string} = {}) {
    const qs = new URLSearchParams();
    if (params.q?.trim()) qs.set('q', params.q.trim());
    if (params.cursor) qs.set('cursor', params.cursor);
    const suffix = qs.size > 0 ? `?${qs.toString()}` : '';
    return fetchClient<ChatTopicList>(`/chats/topics${suffix}`, 'GET', {allow404: true});
}

/** 404 → Next.js not-found page (used by the topic route). */
export async function getTopic(topicId: string) {
    if (!guidSchema.safeParse(topicId).success) return invalid('Invalid topic id');
    return fetchClient<ChatTopic>(`/chats/topics/${topicId}`, 'GET');
}

/** 404 → Next.js not-found page (used by the topic route). */
export async function getMessages(topicId: string) {
    if (!guidSchema.safeParse(topicId).success) return invalid('Invalid topic id');
    return fetchClient<ChatMessage[]>(`/chats/topics/${topicId}/messages`, 'GET');
}

export async function createTopic(modelId?: string) {
    const result = await fetchClient<ChatTopic>('/chats/topics', 'POST', {body: {modelId: modelId ?? null}, allow404: true});
    if (!result.error) refreshChatLayout();
    return result;
}

export async function updateTopic(
    topicId: string,
    patch: {title?: string; isPinned?: boolean; defaultModelId?: string},
) {
    if (!guidSchema.safeParse(topicId).success) return invalid('Invalid topic id');
    const body: {title?: string; isPinned?: boolean; defaultModelId?: string} = {};
    if (patch.title !== undefined) {
        const parsed = renameTopicSchema.safeParse({title: patch.title});
        if (!parsed.success) return invalid(parsed.error.issues[0]?.message ?? 'Invalid title');
        body.title = parsed.data.title;
    }
    if (patch.isPinned !== undefined) body.isPinned = patch.isPinned;
    if (patch.defaultModelId !== undefined) body.defaultModelId = patch.defaultModelId;

    const result = await fetchClient<ChatTopic>(`/chats/topics/${topicId}`, 'PATCH', {body, allow404: true});
    if (!result.error) refreshChatLayout();
    return result;
}

export async function deleteTopic(topicId: string) {
    if (!guidSchema.safeParse(topicId).success) return invalid('Invalid topic id');
    const result = await fetchClient<void>(`/chats/topics/${topicId}`, 'DELETE', {allow404: true});
    if (!result.error) refreshChatLayout();
    return result;
}

/** Not followed by revalidation: the UI updates optimistically and the next refresh reconciles. */
export async function rateMessage(messageId: string, rating: ChatRating | null) {
    if (!guidSchema.safeParse(messageId).success) return invalid('Invalid message id');
    return fetchClient<void>(`/chats/messages/${messageId}/rating`, 'PUT', {body: {rating}, allow404: true});
}
```

- [ ] **Step 3: Verify**

Run (from `webapp/`): `npx tsc --noEmit && npm run lint`
Expected: both exit 0 (no output from `tsc`; `eslint` prints nothing or only pre-existing warnings — note them but do not fix unrelated ones).

- [ ] **Step 4: Commit**

```bash
git add src/lib/fetchClient.ts src/lib/actions/chat-actions.ts
git commit -m "feat(webapp): add chat server actions and PATCH/allow404 to fetchClient"
```

---

### Task 10: SSE proxy route handlers  — **Model: Sonnet**

**Files:**
- Create: `webapp/src/lib/chat/proxy-helpers.ts`
- Create: `webapp/src/lib/chat/stream-proxy.ts`
- Create: `webapp/src/app/api/chat/[topicId]/stream/route.ts`
- Create: `webapp/src/app/api/chat/[topicId]/regenerate/[userMessageId]/route.ts`
- Test: `webapp/src/lib/chat/proxy-helpers.test.ts`

- [ ] **Step 1: Write the failing test**

```ts
import {describe, expect, it} from "vitest";
import {buildClientHeaders, jsonError} from "./proxy-helpers";

describe("buildClientHeaders", () => {
    it("passes only content-type and retry-after, and disables buffering/caching", () => {
        const upstream = new Headers({
            "Content-Type": "text/event-stream", "Retry-After": "30", "Set-Cookie": "a=b", "Server": "kestrel",
        });
        const h = buildClientHeaders(upstream);
        expect(h.get("content-type")).toBe("text/event-stream");
        expect(h.get("retry-after")).toBe("30");
        expect(h.get("set-cookie")).toBeNull();
        expect(h.get("server")).toBeNull();
        expect(h.get("cache-control")).toBe("no-cache, no-transform");
        expect(h.get("x-accel-buffering")).toBe("no");
    });
});

describe("jsonError", () => {
    it("returns the {code,message} envelope the client error mapper expects", async () => {
        const r = jsonError(401, "unauthenticated", "Sign in.");
        expect(r.status).toBe(401);
        expect(await r.json()).toEqual({code: "unauthenticated", message: "Sign in."});
    });
});
```

- [ ] **Step 2: Run to verify it fails**

Run: `npx vitest run src/lib/chat/proxy-helpers.test.ts`
Expected: FAIL — `Failed to resolve import "./proxy-helpers"`.

- [ ] **Step 3: Implement helpers, forwarder and routes**

`webapp/src/lib/chat/proxy-helpers.ts`:

```ts
const FORWARDED = ["content-type", "retry-after"];

/** Headers for the browser response: a whitelist of upstream headers + SSE anti-buffering headers. */
export function buildClientHeaders(upstream: Headers): Headers {
    const headers = new Headers();
    for (const name of FORWARDED) {
        const value = upstream.get(name);
        if (value) headers.set(name, value);
    }
    headers.set("Cache-Control", "no-cache, no-transform");
    headers.set("X-Accel-Buffering", "no");
    return headers;
}

export function jsonError(status: number, code: string, message: string): Response {
    return Response.json({code, message}, {status, headers: {"Cache-Control": "no-store"}});
}
```

`webapp/src/lib/chat/stream-proxy.ts`:

```ts
import type {NextRequest} from "next/server";
import {context, propagation} from "@opentelemetry/api";
import {auth} from "@/auth";
import {createLogger} from "@/lib/logger";
import {buildClientHeaders, jsonError} from "@/lib/chat/proxy-helpers";

const logger = createLogger("chat-stream-proxy");

/**
 * Forwards a chat SSE request to the gateway with the session JWT and pipes the upstream body back
 * unbuffered. `req.signal` is forwarded so a browser abort (Stop button, tab close) cancels the
 * upstream request — ChatService then finalises the message as `stopped`.
 */
export async function proxyChatStream(req: NextRequest, backendPath: string, body: unknown): Promise<Response> {
    const apiUrl = process.env.API_URL;
    if (!apiUrl) return jsonError(500, "misconfigured", "API_URL is not configured.");

    let token: string | undefined;
    try {
        token = (await auth())?.accessToken;
    } catch (e) {
        logger.warn({err: e}, "Failed to read session (stale cookie?)");
    }
    if (!token) return jsonError(401, "unauthenticated", "You must be logged in to do that.");

    const traceCarrier: Record<string, string> = {};
    propagation.inject(context.active(), traceCarrier);

    let upstream: Response;
    try {
        upstream = await fetch(apiUrl + backendPath, {
            method: "POST",
            headers: {
                "Content-Type": "application/json",
                Accept: "text/event-stream",
                Authorization: `Bearer ${token}`,
                ...traceCarrier,
            },
            body: JSON.stringify(body),
            signal: req.signal,
            cache: "no-store",
        });
    } catch (e) {
        if (req.signal.aborted) return new Response(null, {status: 499});
        logger.warn({err: e, backendPath}, "Chat upstream unreachable");
        return jsonError(503, "backend_unavailable", "Backend unavailable. Please try again later.");
    }

    return new Response(upstream.body, {status: upstream.status, headers: buildClientHeaders(upstream.headers)});
}
```

`webapp/src/app/api/chat/[topicId]/stream/route.ts`:

```ts
import type {NextRequest} from "next/server";
import {proxyChatStream} from "@/lib/chat/stream-proxy";
import {jsonError} from "@/lib/chat/proxy-helpers";
import {guidSchema, sendMessageSchema} from "@/lib/schemas/chat";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

export async function POST(req: NextRequest, ctx: {params: Promise<{topicId: string}>}) {
    const {topicId} = await ctx.params;
    if (!guidSchema.safeParse(topicId).success) return jsonError(404, "topic_not_found", "Topic not found.");

    const parsed = sendMessageSchema.safeParse(await req.json().catch(() => null));
    if (!parsed.success) return jsonError(400, "validation", parsed.error.issues[0]?.message ?? "Invalid request.");

    return proxyChatStream(req, `/chats/topics/${topicId}/messages`, parsed.data);
}
```

`webapp/src/app/api/chat/[topicId]/regenerate/[userMessageId]/route.ts`:

```ts
import type {NextRequest} from "next/server";
import {proxyChatStream} from "@/lib/chat/stream-proxy";
import {jsonError} from "@/lib/chat/proxy-helpers";
import {guidSchema, regenerateSchema} from "@/lib/schemas/chat";

export const runtime = "nodejs";
export const dynamic = "force-dynamic";

export async function POST(
    req: NextRequest,
    ctx: {params: Promise<{topicId: string; userMessageId: string}>},
) {
    const {topicId, userMessageId} = await ctx.params;
    if (!guidSchema.safeParse(topicId).success) return jsonError(404, "topic_not_found", "Topic not found.");
    if (!guidSchema.safeParse(userMessageId).success) return jsonError(404, "message_not_found", "Message not found.");

    const parsed = regenerateSchema.safeParse(await req.json().catch(() => ({})));
    if (!parsed.success) return jsonError(400, "validation", parsed.error.issues[0]?.message ?? "Invalid request.");

    return proxyChatStream(
        req,
        `/chats/topics/${topicId}/messages/${userMessageId}/regenerate`,
        {modelId: parsed.data.modelId ?? null},
    );
}
```

- [ ] **Step 4: Verify**

Run: `npx vitest run src/lib/chat/proxy-helpers.test.ts && npx tsc --noEmit && npm run lint`
Expected: `Tests 2 passed`; `tsc` and `lint` exit 0. (If `tsc` rejects the `ctx.params` Promise typing, follow the Next 16 route-handler types in `node_modules/next/dist/docs` or the compiler hint — keep the `Promise<...>` shape.)

- [ ] **Step 5: Commit**

```bash
git add src/lib/chat/proxy-helpers.ts src/lib/chat/proxy-helpers.test.ts src/lib/chat/stream-proxy.ts "src/app/api/chat"
git commit -m "feat(webapp): add SSE proxy route handlers for chat streaming"
```

---

### Task 11: Protected routes, nav entry, layout shell chat mode  — **Model: Haiku**

**Files:** Modify `webapp/src/proxy.ts`, `webapp/src/components/SideMenu.tsx`, `webapp/src/components/LayoutShell.tsx`.

- [ ] **Step 1: `proxy.ts`** — replace the `if (session) { return NextResponse.next(); }` block with:

```ts
    if (session) {
        // Chat is for full accounts only (spec D6): guests are sent to the page that hosts the upgrade form.
        if (nextUrl.pathname.startsWith('/chat') && session.user?.isAnonymous) {
            return NextResponse.redirect(new URL(`/profiles/${session.user.id}?reason=chat`, nextUrl));
        }
        return NextResponse.next();
    }
```

and extend the matcher:

```ts
export const config = {
    matcher: [
        '/questions/ask',
        '/questions/:id/edit',
        '/session',
        '/admin/:path*',
        '/chat',
        '/chat/:path*',
    ]
}
```

- [ ] **Step 2: `SideMenu.tsx`** — import `MessageSquare` and add the entry first in `navLinks`:

```tsx
import {ChevronsRight, ChevronsLeft, MessageSquare} from "lucide-react";
```
```tsx
    const navLinks = [
        {key: 'chat', icon: MessageSquare, text: 'Chat', href: '/chat'},
        {key: 'poker', icon: Dices, text: 'Planning Poker', href: '/'},
        {key: 'home', icon: GraduationCap, text: 'Questions', href: '/questions'},
    ];
```

(`isActive('/chat')` already works via `startsWith`.)

- [ ] **Step 3: `LayoutShell.tsx`** — add chat mode (full-height column, no page scroll, no right sidebar):

```tsx
    const isPokerRoom = /^\/planning-poker\/[0-9a-f]{8}-/.test(pathname);
    const isChat = pathname === '/chat' || pathname.startsWith('/chat/');
```
```tsx
                <main className={`flex-1 bg-background ${isPokerRoom || isChat ? 'overflow-hidden' : 'overflow-y-auto'}`}>
```
```tsx
                {!isPokerRoom && !isChat && (
```

- [ ] **Step 4: Verify** — run `npx tsc --noEmit && npm run lint && npm run lint:design`
Expected: all exit 0.

- [ ] **Step 5: Commit**

```bash
git add src/proxy.ts src/components/SideMenu.tsx src/components/LayoutShell.tsx
git commit -m "feat(webapp): protect /chat routes, add Chat nav entry and chat layout mode"
```

---

### Task 12: `useChatStream` hook  — **Model: Sonnet**

**Files:** Create `webapp/src/lib/hooks/useChatStream.ts`.

Depends on Tasks 5–7. Verified by `tsc` + `lint`; the logic it orchestrates is already unit-tested.

- [ ] **Step 1: Implement**

```ts
'use client';

import {useCallback, useEffect, useRef} from "react";
import {useRouter} from "next/navigation";
import {useChatStore} from "@/lib/hooks/useChatStore";
import {ChatRequestError, isAbortError, streamChat} from "@/lib/chat/stream-client";
import {mapChatError, mapStreamError} from "@/lib/chat/errors";
import {addToast} from "@/lib/toast";

export type SendOptions = {
    /** Called once when the server accepted the message (`start` event). Used to clear the composer. */
    onAccepted?: () => void;
    /** First exchange of a topic: schedule extra refreshes so the async auto-title shows up. */
    isFirstExchange?: boolean;
};

const REFRESH_DELAYS_MS = [1500];
const FIRST_EXCHANGE_REFRESH_DELAYS_MS = [5000, 12000];

export function useChatStream(topicId: string) {
    const router = useRouter();
    const abortRef = useRef<AbortController | null>(null);

    // Leaving the topic aborts the request; ChatService records the reply as `stopped`.
    useEffect(() => () => abortRef.current?.abort(), []);

    const run = useCallback(async (
        url: string,
        body: unknown,
        begin: {userText: string; modelId: string; regenerateOf: string | null},
        options: SendOptions = {},
    ): Promise<{started: boolean}> => {
        const store = useChatStore.getState();
        if (store.status === "streaming") {
            const e = mapChatError({status: 409});
            addToast({title: e.title, description: e.description, color: "warning"});
            return {started: false};
        }

        const streamId = crypto.randomUUID();
        const controller = new AbortController();
        abortRef.current = controller;
        const {dispatch} = store;
        dispatch({type: "begin", streamId, topicId, ...begin});

        let started = false;
        let terminal = false;
        try {
            for await (const ev of streamChat({url, body, signal: controller.signal})) {
                switch (ev.type) {
                    case "start":
                        started = true;
                        dispatch({type: "start", streamId, userMessageId: ev.userMessageId,
                            assistantMessageId: ev.assistantMessageId, modelId: ev.modelId});
                        options.onAccepted?.();
                        break;
                    case "delta":
                        dispatch({type: "delta", streamId, text: ev.text});
                        break;
                    case "done":
                        terminal = true;
                        dispatch({type: "done", streamId});
                        break;
                    case "error":
                        terminal = true;
                        dispatch({type: "interrupted", streamId, error: mapStreamError(ev.code, ev.message)});
                        break;
                }
            }
            if (!terminal) {
                dispatch({type: "interrupted", streamId, error: mapStreamError("stream_closed", "")});
            }
        } catch (e) {
            if (isAbortError(e)) {
                dispatch({type: "stopped", streamId});
            } else if (e instanceof ChatRequestError) {
                dispatch({type: "startFailed", streamId, error: e.info});
                if (e.info.kind !== "guest") {
                    addToast({title: e.info.title, description: e.info.description,
                        color: e.info.kind === "busy" || e.info.kind === "rateLimited" ? "warning" : "danger"});
                }
            } else {
                dispatch({type: "interrupted", streamId, error: mapStreamError("network", "The connection was lost.")});
            }
        } finally {
            if (abortRef.current === controller) abortRef.current = null;
            if (started) {
                router.refresh();
                const delays = options.isFirstExchange
                    ? [...REFRESH_DELAYS_MS, ...FIRST_EXCHANGE_REFRESH_DELAYS_MS]
                    : REFRESH_DELAYS_MS;
                for (const delay of delays) setTimeout(() => router.refresh(), delay);
            }
        }
        return {started};
    }, [router, topicId]);

    const send = useCallback((content: string, modelId: string, options?: SendOptions) =>
        run(`/api/chat/${topicId}/stream`, {content, modelId}, {userText: content, modelId, regenerateOf: null}, options),
    [run, topicId]);

    /** `userMessageId` is the user message whose answer is regenerated (must be the latest turn). */
    const regenerate = useCallback((userMessageId: string, modelId: string) =>
        run(`/api/chat/${topicId}/regenerate/${userMessageId}`, {modelId}, {userText: "", modelId, regenerateOf: userMessageId}),
    [run, topicId]);

    const stop = useCallback(() => abortRef.current?.abort(), []);

    return {send, regenerate, stop};
}
```

- [ ] **Step 2: Verify**

Run: `npx tsc --noEmit && npm run lint`
Expected: exit 0.

- [ ] **Step 3: Commit**

```bash
git add src/lib/hooks/useChatStream.ts
git commit -m "feat(webapp): add useChatStream hook"
```

---

### Task 13: Markdown rendering + code highlighting  — **Model: Haiku**

**Files:** Create `webapp/src/components/chat/MarkdownContent.tsx`, `webapp/src/components/chat/CodeBlock.tsx`; modify `webapp/src/app/globals.css`.

- [ ] **Step 1: `CodeBlock.tsx`**

```tsx
'use client';

import {useRef, useState, type ReactNode} from "react";
import {Check, Copy} from "lucide-react";
import {Surface} from "@/components/ui/Surface";

/** `<pre>` wrapper for fenced code blocks with a copy button. Highlighting comes from rehype-highlight classes. */
export default function CodeBlock({children}: {children?: ReactNode}) {
    const preRef = useRef<HTMLPreElement>(null);
    const [copied, setCopied] = useState(false);

    async function copy() {
        const text = preRef.current?.textContent ?? "";
        try {
            await navigator.clipboard.writeText(text);
            setCopied(true);
            setTimeout(() => setCopied(false), 1500);
        } catch {
            /* clipboard blocked (insecure context) — nothing to do */
        }
    }

    return (
        <Surface level={3} variant="sunken" rounded="rounded-xl" className="relative my-3 not-prose">
            <button
                type="button"
                onClick={copy}
                aria-label={copied ? "Copied" : "Copy code"}
                className="absolute right-2 top-2 rounded-lg p-1.5 text-foreground-500 transition-colors hover:bg-content2 hover:text-foreground-800"
            >
                {copied ? <Check className="h-4 w-4"/> : <Copy className="h-4 w-4"/>}
            </button>
            <pre ref={preRef} className="overflow-x-auto p-4 pr-10 text-sm leading-relaxed text-foreground-800">
                {children}
            </pre>
        </Surface>
    );
}
```

- [ ] **Step 2: `MarkdownContent.tsx`**

```tsx
'use client';

import {memo} from "react";
import ReactMarkdown, {type Components} from "react-markdown";
import remarkGfm from "remark-gfm";
import rehypeHighlight from "rehype-highlight";
import CodeBlock from "@/components/chat/CodeBlock";

// NOTE: no rehype-raw — raw HTML in model output is rendered as inert text, and react-markdown's
// default urlTransform drops javascript: URLs. Content is markdown, never HTML (spec §3.1).
const components: Components = {
    a: ({href, children}) => (
        <a href={href} target="_blank" rel="noopener noreferrer nofollow" className="text-primary underline underline-offset-2">
            {children}
        </a>
    ),
    pre: ({children}) => <CodeBlock>{children}</CodeBlock>,
    table: ({children}) => (
        <div className="my-3 overflow-x-auto">
            <table className="w-full text-sm">{children}</table>
        </div>
    ),
};

function MarkdownContentBase({content}: {content: string}) {
    return (
        <div className="prose prose-sm max-w-none break-words text-foreground-800 dark:prose-invert
            prose-p:my-2 prose-headings:text-foreground-800 prose-strong:text-foreground-800
            prose-code:rounded prose-code:bg-content3 prose-code:px-1 prose-code:py-0.5
            prose-code:before:content-none prose-code:after:content-none
            [&_pre_code]:bg-transparent [&_pre_code]:p-0">
            <ReactMarkdown
                remarkPlugins={[remarkGfm]}
                rehypePlugins={[[rehypeHighlight, {detect: false, ignoreMissing: true}]]}
                components={components}
            >
                {content}
            </ReactMarkdown>
        </div>
    );
}

/** Memoised: while streaming only the last bubble's `content` changes. */
const MarkdownContent = memo(MarkdownContentBase);
export default MarkdownContent;
```

- [ ] **Step 3: Append to `webapp/src/app/globals.css`** (token-based syntax colours; no hex)

```css
/* Chat code highlighting: rehype-highlight emits .hljs-* classes; colours come from theme tokens. */
.hljs-comment, .hljs-quote { color: var(--foreground-400); font-style: italic; }
.hljs-keyword, .hljs-selector-tag, .hljs-literal, .hljs-built_in { color: var(--primary-600); }
.hljs-string, .hljs-regexp, .hljs-addition { color: var(--success-600); }
.hljs-number, .hljs-symbol, .hljs-bullet, .hljs-variable, .hljs-template-variable { color: var(--warning-600); }
.hljs-title, .hljs-section, .hljs-function .hljs-title, .hljs-class .hljs-title { color: var(--secondary-600); }
.hljs-attr, .hljs-attribute, .hljs-name, .hljs-tag, .hljs-type { color: var(--primary-500); }
.hljs-deletion, .hljs-meta { color: var(--danger-500); }
.hljs-emphasis { font-style: italic; }
.hljs-strong { font-weight: 600; }
```

- [ ] **Step 4: Verify**

Run: `npx tsc --noEmit && npm run lint && npm run lint:design`
Expected: all exit 0. If `lint:design` flags `bg-content3`/`prose-code:bg-content3` or the `[&_pre_code]` arbitrary variants, add a `// design-lint-ignore` comment on the preceding line only if the rule is a false positive, and say so in the report.

- [ ] **Step 5: Commit**

```bash
git add src/components/chat/MarkdownContent.tsx src/components/chat/CodeBlock.tsx src/app/globals.css
git commit -m "feat(webapp): add safe markdown rendering with code highlighting"
```

---

### Task 14: `ModelSelect` and `Composer`  — **Model: Sonnet**

**Files:** Create `webapp/src/components/chat/ModelSelect.tsx`, `webapp/src/components/chat/Composer.tsx`.

- [ ] **Step 1: `ModelSelect.tsx`**

```tsx
'use client';

import {SelectField} from "@/components/ui/SelectField";
import type {ChatModel} from "@/lib/types/chat";

export default function ModelSelect({models, value, onChange, className}: {
    models: ChatModel[];
    value: string;
    onChange: (modelId: string) => void;
    className?: string;
}) {
    return (
        <SelectField
            aria-label="Model"
            className={className}
            options={models.map(m => ({id: m.id, label: m.displayName}))}
            value={value}
            onChange={onChange}
        />
    );
}
```

- [ ] **Step 2: `Composer.tsx`**

```tsx
'use client';

import {useState, type KeyboardEvent} from "react";
import {ArrowUp, Square} from "lucide-react";
import {Button} from "@/components/ui/Button";
import {TextAreaField} from "@/components/ui/Field";
import {Surface} from "@/components/ui/Surface";
import ModelSelect from "@/components/chat/ModelSelect";
import {MAX_MESSAGE_CHARS} from "@/lib/schemas/chat";
import type {ChatModel} from "@/lib/types/chat";

type Props = {
    models: ChatModel[];
    modelId: string;
    onModelChange: (modelId: string) => void;
    /** `clear` empties the textarea; call it once the message was accepted (keeps the text on failures). */
    onSend: (text: string, clear: () => void) => void;
    onStop?: () => void;
    isStreaming?: boolean;
    initialText?: string;
    autoFocus?: boolean;
};

export default function Composer({models, modelId, onModelChange, onSend, onStop, isStreaming = false, initialText = "", autoFocus}: Props) {
    const [text, setText] = useState(initialText);
    const trimmed = text.trim();
    const tooLong = text.length > MAX_MESSAGE_CHARS;
    const canSend = trimmed.length > 0 && !tooLong && !isStreaming && modelId !== "";

    function submit() {
        if (!canSend) return;
        onSend(trimmed, () => setText(""));
    }

    function onKeyDown(e: KeyboardEvent<HTMLTextAreaElement>) {
        // Enter sends, Shift+Enter inserts a newline; ignore Enter while an IME composition is active.
        if (e.key === "Enter" && !e.shiftKey && !e.nativeEvent.isComposing) {
            e.preventDefault();
            submit();
        }
    }

    return (
        <Surface level={2} className="flex flex-col gap-2 p-3">
            <TextAreaField
                aria-label="Message"
                placeholder="Message the model…  (Enter to send, Shift+Enter for a new line)"
                rows={3}
                value={text}
                onValueChange={setText}
                onKeyDown={onKeyDown}
                autoFocus={autoFocus}
                isInvalid={tooLong}
                errorMessage={tooLong ? `Message is too long (${text.length}/${MAX_MESSAGE_CHARS})` : undefined}
            />
            <div className="flex items-center justify-between gap-3">
                <ModelSelect models={models} value={modelId} onChange={onModelChange} className="w-56"/>
                {isStreaming ? (
                    <Button isIconOnly aria-label="Stop generating" variant="secondary" onPress={onStop}>
                        <Square className="h-4 w-4"/>
                    </Button>
                ) : (
                    <Button isIconOnly aria-label="Send message" isDisabled={!canSend} onPress={submit}>
                        <ArrowUp className="h-4 w-4"/>
                    </Button>
                )}
            </div>
        </Surface>
    );
}
```

- [ ] **Step 3: Verify**

Run: `npx tsc --noEmit && npm run lint && npm run lint:design`
Expected: exit 0. If `SelectField`'s `className="w-56"` does not constrain width because of `fullWidth`, wrap `ModelSelect` in a `<div className="w-56">` instead (adjust and note it).

- [ ] **Step 4: Commit**

```bash
git add src/components/chat/ModelSelect.tsx src/components/chat/Composer.tsx
git commit -m "feat(webapp): add chat ModelSelect and Composer"
```

---

### Task 15: Topic sidebar  — **Model: Sonnet**

**Files:** Create `webapp/src/lib/hooks/useDebouncedValue.ts`, `webapp/src/components/chat/TopicItem.tsx`, `webapp/src/components/chat/TopicSidebar.tsx`.

- [ ] **Step 1: `useDebouncedValue.ts`**

```ts
import {useEffect, useState} from "react";

export function useDebouncedValue<T>(value: T, delayMs: number): T {
    const [debounced, setDebounced] = useState(value);
    useEffect(() => {
        const t = setTimeout(() => setDebounced(value), delayMs);
        return () => clearTimeout(t);
    }, [value, delayMs]);
    return debounced;
}
```

- [ ] **Step 2: `TopicItem.tsx`** — row with link, `⋯` menu (Pin/Unpin, Rename, Delete), inline rename, delete confirmation.

```tsx
'use client';

import {useState} from "react";
import Link from "next/link";
import {useRouter} from "next/navigation";
import {Dropdown, Label} from "@heroui/react";
import {MoreHorizontal, Pin} from "lucide-react";
import clsx from "clsx";
import {TextInput} from "@/components/ui/Field";
import ConfirmDeleteDialog from "@/app/(main)/admin/_components/ConfirmDeleteDialog";
import {deleteTopic, updateTopic} from "@/lib/actions/chat-actions";
import {errorToast} from "@/lib/toast";
import type {ChatTopic} from "@/lib/types/chat";

export type TopicChange =
    | {kind: "rename"; id: string; title: string}
    | {kind: "pin"; id: string; isPinned: boolean}
    | {kind: "delete"; id: string};

export default function TopicItem({topic, active, onNavigate, onChanged}: {
    topic: ChatTopic;
    active: boolean;
    onNavigate?: () => void;
    onChanged: (change: TopicChange) => void;
}) {
    const router = useRouter();
    const [renaming, setRenaming] = useState(false);
    const [title, setTitle] = useState(topic.title);
    const [confirmOpen, setConfirmOpen] = useState(false);
    const [busy, setBusy] = useState(false);

    async function commitRename() {
        const next = title.trim();
        setRenaming(false);
        if (!next || next === topic.title) { setTitle(topic.title); return; }
        const {error} = await updateTopic(topic.id, {title: next});
        if (error) { errorToast(error); setTitle(topic.title); return; }
        onChanged({kind: "rename", id: topic.id, title: next});
    }

    async function togglePin() {
        const isPinned = !topic.isPinned;
        const {error} = await updateTopic(topic.id, {isPinned});
        if (error) { errorToast(error); return; }
        onChanged({kind: "pin", id: topic.id, isPinned});
    }

    async function confirmDelete() {
        setBusy(true);
        const {error} = await deleteTopic(topic.id);
        setBusy(false);
        if (error && error.status !== 404) { errorToast(error); return; }
        setConfirmOpen(false);
        onChanged({kind: "delete", id: topic.id});
        if (active) router.replace("/chat");
    }

    return (
        <li className="group relative">
            {renaming ? (
                <TextInput
                    aria-label="Topic title"
                    value={title}
                    onValueChange={setTitle}
                    autoFocus
                    onBlur={commitRename}
                    onKeyDown={(e) => {
                        if (e.key === "Enter") void commitRename();
                        if (e.key === "Escape") { setTitle(topic.title); setRenaming(false); }
                    }}
                />
            ) : (
                <Link
                    href={`/chat/${topic.id}`}
                    onClick={onNavigate}
                    className={clsx(
                        "flex items-center gap-2 rounded-xl py-2 pl-3 pr-9 text-sm transition-colors",
                        active ? "bg-content3 text-foreground-800 shadow-raise-sm" : "text-foreground-600 hover:bg-content2",
                    )}
                >
                    {topic.isPinned && <Pin className="h-3.5 w-3.5 shrink-0 text-foreground-400"/>}
                    <span className="truncate">{topic.title}</span>
                </Link>
            )}

            {!renaming && (
                <div className="absolute right-1 top-1/2 -translate-y-1/2 opacity-0 transition-opacity focus-within:opacity-100 group-hover:opacity-100">
                    <Dropdown>
                        <Dropdown.Trigger aria-label="Topic actions" className="rounded-lg p-1.5 text-foreground-500 hover:bg-content3">
                            <MoreHorizontal className="h-4 w-4"/>
                        </Dropdown.Trigger>
                        <Dropdown.Popover>
                            <Dropdown.Menu>
                                <Dropdown.Item id="pin" textValue="Pin" onPress={togglePin}>
                                    <Label>{topic.isPinned ? "Unpin" : "Pin"}</Label>
                                </Dropdown.Item>
                                <Dropdown.Item id="rename" textValue="Rename" onPress={() => { setTitle(topic.title); setRenaming(true); }}>
                                    <Label>Rename</Label>
                                </Dropdown.Item>
                                <Dropdown.Item id="delete" textValue="Delete" variant="danger" onPress={() => setConfirmOpen(true)}>
                                    <Label>Delete</Label>
                                </Dropdown.Item>
                            </Dropdown.Menu>
                        </Dropdown.Popover>
                    </Dropdown>
                </div>
            )}

            <ConfirmDeleteDialog
                isOpen={confirmOpen}
                onClose={() => setConfirmOpen(false)}
                title="Delete chat"
                isLoading={busy}
                onConfirm={confirmDelete}
            >
                Delete &quot;{topic.title}&quot; and all its messages? This cannot be undone.
            </ConfirmDeleteDialog>
        </li>
    );
}
```

- [ ] **Step 3: `TopicSidebar.tsx`**

```tsx
'use client';

import {useCallback, useEffect, useRef, useState} from "react";
import Link from "next/link";
import {usePathname} from "next/navigation";
import {Pin, Plus, Search} from "lucide-react";
import {buttonVariants} from "@heroui/react";
import {TextInput} from "@/components/ui/Field";
import TopicItem, {type TopicChange} from "@/components/chat/TopicItem";
import {listTopics} from "@/lib/actions/chat-actions";
import {useDebouncedValue} from "@/lib/hooks/useDebouncedValue";
import {applyDelete, applyPinned, applyRename, groupTopicsByDate, type TopicLists} from "@/lib/chat/topic-list";
import type {ChatTopic, ChatTopicList} from "@/lib/types/chat";

type SearchResults = {q: string; topics: ChatTopic[]};

export default function TopicSidebar({initial, onNavigate}: {initial: ChatTopicList; onNavigate?: () => void}) {
    const pathname = usePathname();
    const activeId = pathname.startsWith("/chat/") ? pathname.split("/")[2] : null;

    // Server data is authoritative: when a refresh delivers a new `initial`, reset the local copy.
    const [seenInitial, setSeenInitial] = useState(initial);
    const [lists, setLists] = useState<TopicLists>({pinned: initial.pinned, items: initial.items});
    const [nextCursor, setNextCursor] = useState<string | null>(initial.nextCursor);
    if (seenInitial !== initial) {
        setSeenInitial(initial);
        setLists({pinned: initial.pinned, items: initial.items});
        setNextCursor(initial.nextCursor);
    }

    const [query, setQuery] = useState("");
    const debounced = useDebouncedValue(query, 300).trim();
    const [results, setResults] = useState<SearchResults | null>(null);

    useEffect(() => {
        if (!debounced) return;
        let cancelled = false;
        void listTopics({q: debounced}).then(({data}) => {
            if (!cancelled) setResults({q: debounced, topics: data?.items ?? []});
        });
        return () => { cancelled = true; };
    }, [debounced]);

    const searching = debounced.length > 0;
    const searchTopics = searching && results?.q === debounced ? results.topics : null;

    const loadingRef = useRef(false);
    const loadMore = useCallback(async () => {
        if (loadingRef.current || !nextCursor) return;
        loadingRef.current = true;
        const {data} = await listTopics({cursor: nextCursor});
        loadingRef.current = false;
        if (!data) return;
        setLists(l => ({...l, items: [...l.items, ...data.items.filter(n => !l.items.some(i => i.id === n.id))]}));
        setNextCursor(data.nextCursor);
    }, [nextCursor]);

    const sentinel = useRef<HTMLDivElement>(null);
    useEffect(() => {
        const el = sentinel.current;
        if (!el || searching) return;
        const io = new IntersectionObserver(entries => { if (entries[0]?.isIntersecting) void loadMore(); });
        io.observe(el);
        return () => io.disconnect();
    }, [loadMore, searching]);

    function onChanged(change: TopicChange) {
        setLists(l => change.kind === "rename" ? applyRename(l, change.id, change.title)
            : change.kind === "pin" ? applyPinned(l, change.id, change.isPinned)
            : applyDelete(l, change.id));
        setResults(r => {
            if (!r) return r;
            if (change.kind === "delete") return {...r, topics: r.topics.filter(t => t.id !== change.id)};
            if (change.kind === "rename") return {...r, topics: r.topics.map(t => t.id === change.id ? {...t, title: change.title} : t)};
            return {...r, topics: r.topics.map(t => t.id === change.id ? {...t, isPinned: change.isPinned} : t)};
        });
    }

    const renderItem = (t: ChatTopic) => (
        <TopicItem key={t.id} topic={t} active={t.id === activeId} onNavigate={onNavigate} onChanged={onChanged}/>
    );

    return (
        <div className="flex h-full min-h-0 flex-col gap-3">
            <Link href="/chat" onClick={onNavigate} className={buttonVariants({variant: "primary", className: "w-full"})}>
                <Plus className="h-4 w-4"/> New chat
            </Link>

            <TextInput
                aria-label="Search chats"
                placeholder="Search chats"
                value={query}
                onValueChange={setQuery}
                startContent={<Search className="h-4 w-4 text-foreground-400"/>}
                isClearable
                onClear={() => setQuery("")}
            />

            <nav aria-label="Chats" className="min-h-0 flex-1 overflow-y-auto pr-1">
                {searching ? (
                    searchTopics === null ? (
                        <p className="px-3 py-2 text-sm text-foreground-400">Searching…</p>
                    ) : searchTopics.length === 0 ? (
                        <p className="px-3 py-2 text-sm text-foreground-400">No chats found.</p>
                    ) : (
                        <ul className="flex flex-col gap-0.5">{searchTopics.map(renderItem)}</ul>
                    )
                ) : (
                    <>
                        {lists.pinned.length > 0 && (
                            <section className="mb-3">
                                <h3 className="mb-1 flex items-center gap-1.5 px-3 text-xs font-semibold uppercase tracking-wide text-foreground-400">
                                    <Pin className="h-3 w-3"/> Pinned
                                </h3>
                                <ul className="flex flex-col gap-0.5">{lists.pinned.map(renderItem)}</ul>
                            </section>
                        )}
                        {groupTopicsByDate(lists.items).map(group => (
                            <section key={group.label} className="mb-3">
                                <h3 className="mb-1 px-3 text-xs font-semibold uppercase tracking-wide text-foreground-400">{group.label}</h3>
                                <ul className="flex flex-col gap-0.5">{group.topics.map(renderItem)}</ul>
                            </section>
                        ))}
                        {lists.pinned.length === 0 && lists.items.length === 0 && (
                            <p className="px-3 py-2 text-sm text-foreground-400">No chats yet. Start one!</p>
                        )}
                        <div ref={sentinel} className="h-px"/>
                    </>
                )}
            </nav>
        </div>
    );
}
```

- [ ] **Step 4: Verify**

Run: `npx tsc --noEmit && npm run lint && npm run lint:design`
Expected: exit 0. Likely friction points to fix inline (and mention in the report): `Dropdown.Trigger` prop typings (`aria-label`), `TextInput` accepting `onBlur`/`onKeyDown`/`autoFocus` (they are native input props and should type-check), and `react-hooks` lint rules about the derived-state-reset block (it is the React-documented "adjust state during render" pattern; if the repo's lint rejects it, switch to a `key={...}` remount from the layout instead).

- [ ] **Step 5: Commit**

```bash
git add src/lib/hooks/useDebouncedValue.ts src/components/chat/TopicItem.tsx src/components/chat/TopicSidebar.tsx
git commit -m "feat(webapp): add chat topic sidebar with pin, rename, delete and search"
```

---

### Task 16: Chat shell + `chat/layout.tsx` (two columns, mobile drawer)  — **Model: Sonnet**

**Files:** Create `webapp/src/components/chat/ChatShell.tsx`, `webapp/src/app/(main)/chat/layout.tsx`.

- [ ] **Step 1: `ChatShell.tsx`**

```tsx
'use client';

import {useState, type ReactNode} from "react";
import {Drawer} from "@heroui/react";
import {Menu} from "lucide-react";
import {Button} from "@/components/ui/Button";
import {Surface} from "@/components/ui/Surface";

/** Desktop: fixed 288px sidebar column. Mobile: sidebar lives in a left HeroUI Drawer behind a menu button. */
export default function ChatShell({renderSidebar, children}: {
    /** Receives `onNavigate` so the mobile drawer closes after picking a topic. */
    renderSidebar: (onNavigate?: () => void) => ReactNode;
    children: ReactNode;
}) {
    const [open, setOpen] = useState(false);

    return (
        <div className="flex h-full min-h-0">
            <Surface as="aside" level={1} variant="flat" rounded={false} className="hidden w-72 shrink-0 p-3 md:block">
                {renderSidebar()}
            </Surface>

            <div className="flex min-h-0 min-w-0 flex-1 flex-col">
                <div className="flex items-center gap-2 p-2 md:hidden">
                    <Button isIconOnly variant="secondary" aria-label="Open chats" onPress={() => setOpen(true)}>
                        <Menu className="h-4 w-4"/>
                    </Button>
                    <span className="text-sm font-medium text-foreground-600">Chats</span>
                </div>
                {children}
            </div>

            <Drawer.Backdrop isOpen={open} onOpenChange={setOpen}>
                <Drawer.Content placement="left">
                    <Drawer.Dialog>
                        <Drawer.Body className="p-3">{renderSidebar(() => setOpen(false))}</Drawer.Body>
                    </Drawer.Dialog>
                </Drawer.Content>
            </Drawer.Backdrop>
        </div>
    );
}
```

(`ChatShell` is a client component, so `renderSidebar` cannot be a function passed from a server component. Therefore the **layout passes the sidebar via a client wrapper** — see Step 2.)

- [ ] **Step 2: `src/app/(main)/chat/layout.tsx`** (server) with a tiny client adapter

First create `webapp/src/components/chat/ChatLayoutClient.tsx`:

```tsx
'use client';

import type {ReactNode} from "react";
import ChatShell from "@/components/chat/ChatShell";
import TopicSidebar from "@/components/chat/TopicSidebar";
import type {ChatTopicList} from "@/lib/types/chat";

export default function ChatLayoutClient({initial, children}: {initial: ChatTopicList; children: ReactNode}) {
    return (
        <ChatShell renderSidebar={(onNavigate) => <TopicSidebar initial={initial} onNavigate={onNavigate}/>}>
            {children}
        </ChatShell>
    );
}
```

Then `webapp/src/app/(main)/chat/layout.tsx`:

```tsx
import type {ReactNode} from "react";
import ChatLayoutClient from "@/components/chat/ChatLayoutClient";
import {listTopics} from "@/lib/actions/chat-actions";
import type {ChatTopicList} from "@/lib/types/chat";

const EMPTY: ChatTopicList = {pinned: [], items: [], nextCursor: null};

export default async function ChatLayout({children}: {children: ReactNode}) {
    const {data} = await listTopics();
    return <ChatLayoutClient initial={data ?? EMPTY}>{children}</ChatLayoutClient>;
}
```

Add the new file to the commit list below. (File-table note: `ChatLayoutClient.tsx` belongs to this task.)

- [ ] **Step 3: Verify**

Run: `npx tsc --noEmit && npm run lint && npm run lint:design`
Expected: exit 0. If the HeroUI `Drawer.Backdrop` prop names differ (`isOpen`/`onOpenChange` mirror `Modal.Backdrop` used in `components/ui/Dialog.tsx`), follow the compiler errors against `node_modules/@heroui/react/dist/components/drawer/drawer.d.ts`.

- [ ] **Step 4: Commit**

```bash
git add src/components/chat/ChatShell.tsx src/components/chat/ChatLayoutClient.tsx "src/app/(main)/chat/layout.tsx"
git commit -m "feat(webapp): add chat layout with sidebar column and mobile drawer"
```

---

### Task 17: `/chat` empty state (create topic + first send)  — **Model: Sonnet**

**Files:** Create `webapp/src/components/chat/NewChat.tsx`, `webapp/src/app/(main)/chat/page.tsx`.

- [ ] **Step 1: `NewChat.tsx`**

```tsx
'use client';

import {useState} from "react";
import {useRouter} from "next/navigation";
import {MessageSquare} from "lucide-react";
import Composer from "@/components/chat/Composer";
import ChatGuestBanner from "@/components/chat/ChatGuestBanner";
import {createTopic} from "@/lib/actions/chat-actions";
import {useChatStore} from "@/lib/hooks/useChatStore";
import {mapChatError, type ChatErrorInfo} from "@/lib/chat/errors";
import {readStoredModel, resolveModelId, writeStoredModel} from "@/lib/chat/model-select";
import {addToast} from "@/lib/toast";
import type {ChatModel} from "@/lib/types/chat";

export default function NewChat({models}: {models: ChatModel[]}) {
    const router = useRouter();
    const queueStart = useChatStore(s => s.queueStart);
    const [modelId, setModelId] = useState(() => resolveModelId({models, stored: readStoredModel()}) ?? "");
    const [guestError, setGuestError] = useState<ChatErrorInfo | null>(null);

    async function onSend(text: string, clear: () => void) {
        const {data, error} = await createTopic(modelId);
        if (error || !data) {
            const info = mapChatError({status: error?.status});
            if (info.kind === "guest") setGuestError(info);
            else addToast({title: info.title, description: error?.message ?? info.description, color: "danger"});
            return; // composer text is preserved
        }
        clear();
        queueStart({topicId: data.id, content: text, modelId});
        router.replace(`/chat/${data.id}`);
    }

    return (
        <div className="mx-auto flex h-full w-full max-w-3xl flex-col justify-center gap-6 px-4 py-8">
            <div className="text-center">
                <MessageSquare className="mx-auto mb-3 h-10 w-10 text-primary"/>
                <h1 className="text-3xl font-semibold text-foreground-800">What can I help with?</h1>
                <p className="mt-1 text-foreground-500">Pick a model and start a new chat.</p>
            </div>
            {guestError && <ChatGuestBanner/>}
            {models.length === 0 && (
                <p className="text-center text-sm text-danger">No models are available right now.</p>
            )}
            <Composer
                models={models}
                modelId={modelId}
                onModelChange={(id) => { setModelId(id); writeStoredModel(id); }}
                onSend={onSend}
                autoFocus
            />
        </div>
    );
}
```

- [ ] **Step 2: `src/app/(main)/chat/page.tsx`**

```tsx
import NewChat from "@/components/chat/NewChat";
import {listModels} from "@/lib/actions/chat-actions";

export const metadata = {title: "Chat · Overflow"};

export default async function ChatPage() {
    const {data: models} = await listModels();
    return <NewChat models={models ?? []}/>;
}
```

`ChatGuestBanner` is created in Task 18; **implement Task 18's `ChatGuestBanner` first if you work out of order**, or temporarily keep this task uncommitted until Task 18 step 1 is done. (Preferred order: do Task 18 Step 1 right before this task's Step 3.)

- [ ] **Step 3: Verify** (after `ChatGuestBanner` exists)

Run: `npx tsc --noEmit && npm run lint && npm run lint:design`
Expected: exit 0.

- [ ] **Step 4: Commit**

```bash
git add src/components/chat/NewChat.tsx "src/app/(main)/chat/page.tsx"
git commit -m "feat(webapp): add /chat empty state with first-message flow"
```

---

### Task 18: Message UI (`ChatGuestBanner`, `RatingButtons`, `MessageBubble`)  — **Model: Sonnet**

> Order note: execute Step 1 (`ChatGuestBanner`) before Task 17 Step 3.

**Files:** Create `webapp/src/components/chat/ChatGuestBanner.tsx`, `RatingButtons.tsx`, `MessageBubble.tsx`.

- [ ] **Step 1: `ChatGuestBanner.tsx`**

```tsx
'use client';

import {useSession} from "next-auth/react";
import {LinkButton} from "@/components/ui/Button";
import {Surface} from "@/components/ui/Surface";

/** Shown when the backend answers 403: guests must upgrade to a full account before using chat. */
export default function ChatGuestBanner() {
    const {data: session} = useSession();
    const href = session?.user?.id ? `/profiles/${session.user.id}` : "/";
    return (
        <Surface level={2} className="flex flex-col items-start gap-3 p-4 sm:flex-row sm:items-center sm:justify-between">
            <div>
                <h2 className="font-semibold text-foreground-800">Upgrade your account to use chat</h2>
                <p className="text-sm text-foreground-500">Chat is available to registered accounts. Guest accounts can still use Planning Poker.</p>
            </div>
            <LinkButton href={href} variant="primary">Upgrade account</LinkButton>
        </Surface>
    );
}
```

(Confirm `useSession` works: check that `SessionProvider` wraps the app — `UserMenu` uses `signOut` from `next-auth/react`. If there is no `SessionProvider`, replace `useSession` with a `userId?: string` prop supplied by the server page and drop the hook.)

- [ ] **Step 2: `RatingButtons.tsx`**

```tsx
'use client';

import {useState} from "react";
import {ThumbsDown, ThumbsUp} from "lucide-react";
import clsx from "clsx";
import {rateMessage} from "@/lib/actions/chat-actions";
import {errorToast} from "@/lib/toast";
import type {ChatRating} from "@/lib/types/chat";

export default function RatingButtons({messageId, rating}: {messageId: string; rating: ChatRating | null}) {
    const [local, setLocal] = useState<ChatRating | null>(rating);
    const [seen, setSeen] = useState(rating);
    if (seen !== rating) { setSeen(rating); setLocal(rating); } // server value changed after a refresh

    async function rate(value: ChatRating) {
        const next = local === value ? null : value; // clicking the active rating clears it
        const previous = local;
        setLocal(next);
        const {error} = await rateMessage(messageId, next);
        if (error) { setLocal(previous); errorToast(error); }
    }

    const cls = (active: boolean) => clsx(
        "rounded-lg p-1.5 transition-colors hover:bg-content3",
        active ? "text-primary" : "text-foreground-500",
    );

    return (
        <>
            <button type="button" aria-label="Good response" aria-pressed={local === "up"} className={cls(local === "up")} onClick={() => rate("up")}>
                <ThumbsUp className="h-4 w-4"/>
            </button>
            <button type="button" aria-label="Bad response" aria-pressed={local === "down"} className={cls(local === "down")} onClick={() => rate("down")}>
                <ThumbsDown className="h-4 w-4"/>
            </button>
        </>
    );
}
```

- [ ] **Step 3: `MessageBubble.tsx`** — exports `UserBubble`, `AssistantMessage` (persisted, with variants), `AssistantDraft`.

```tsx
'use client';

import {useState} from "react";
import {Chip, Spinner} from "@heroui/react";
import {ChevronLeft, ChevronRight, Copy, RotateCw} from "lucide-react";
import MarkdownContent from "@/components/chat/MarkdownContent";
import RatingButtons from "@/components/chat/RatingButtons";
import {Button} from "@/components/ui/Button";
import {Surface} from "@/components/ui/Surface";
import {clampVariantIndex} from "@/lib/chat/turns";
import type {ChatErrorInfo} from "@/lib/chat/errors";
import type {ChatMessage} from "@/lib/types/chat";

export function UserBubble({text}: {text: string}) {
    return (
        <div className="flex justify-end">
            <Surface level={3} className="max-w-[85%] whitespace-pre-wrap break-words px-4 py-2.5 text-foreground-800">
                {text}
            </Surface>
        </div>
    );
}

const iconBtn = "rounded-lg p-1.5 text-foreground-500 transition-colors hover:bg-content3";

export function AssistantMessage({userMessageId, variants, modelNames, canRegenerate, onRegenerate}: {
    userMessageId: string;
    variants: ChatMessage[];
    modelNames: Record<string, string>;
    /** True only for the latest turn while no generation is running. */
    canRegenerate: boolean;
    onRegenerate: (userMessageId: string) => void;
}) {
    const [selected, setSelected] = useState<number | undefined>(undefined);
    const [seenCount, setSeenCount] = useState(variants.length);
    if (seenCount !== variants.length) { setSeenCount(variants.length); setSelected(undefined); } // jump to the newest variant

    const index = clampVariantIndex(selected, variants.length);
    const msg = variants[index];
    if (!msg) return null;
    const interrupted = msg.status !== "completed";

    return (
        <div className="flex max-w-3xl flex-col gap-1.5">
            <Surface level={2} className="px-4 py-3">
                {msg.content ? <MarkdownContent content={msg.content}/> : <p className="text-sm italic text-foreground-400">No content.</p>}
                {interrupted && (
                    <Chip size="sm" variant="soft" color="warning" className="mt-2">
                        {msg.status === "stopped" ? "Stopped" : "Interrupted"}
                    </Chip>
                )}
            </Surface>
            <div className="flex flex-wrap items-center gap-0.5 px-1 text-xs text-foreground-500">
                {msg.modelId && <span className="mr-2">{modelNames[msg.modelId] ?? msg.modelId}</span>}
                {variants.length > 1 && (
                    <span className="mr-2 inline-flex items-center">
                        <button type="button" aria-label="Previous answer" className={iconBtn} disabled={index === 0} onClick={() => setSelected(index - 1)}>
                            <ChevronLeft className="h-4 w-4"/>
                        </button>
                        <span className="tabular-nums">{index + 1}/{variants.length}</span>
                        <button type="button" aria-label="Next answer" className={iconBtn} disabled={index === variants.length - 1} onClick={() => setSelected(index + 1)}>
                            <ChevronRight className="h-4 w-4"/>
                        </button>
                    </span>
                )}
                <button type="button" aria-label="Copy answer" className={iconBtn} onClick={() => navigator.clipboard.writeText(msg.content).catch(() => undefined)}>
                    <Copy className="h-4 w-4"/>
                </button>
                <RatingButtons messageId={msg.id} rating={msg.rating}/>
                {canRegenerate && (
                    <Button size="sm" variant="ghost" startContent={<RotateCw className="h-3.5 w-3.5"/>} onPress={() => onRegenerate(userMessageId)}>
                        {interrupted ? "Retry" : "Regenerate"}
                    </Button>
                )}
            </div>
        </div>
    );
}

export function AssistantDraft({text, waitingFirstDelta, interrupted, error, canRetry, onRetry}: {
    text: string;
    waitingFirstDelta: boolean;
    interrupted: boolean;
    error: ChatErrorInfo | null;
    canRetry: boolean;
    onRetry: () => void;
}) {
    return (
        <div className="flex max-w-3xl flex-col gap-1.5">
            <Surface level={2} className="px-4 py-3">
                {text && <MarkdownContent content={text}/>}
                {waitingFirstDelta && (
                    <p className="flex items-center gap-2 text-sm text-foreground-500">
                        <Spinner size="sm"/> Model is loading — the first reply can take a minute…
                    </p>
                )}
                {interrupted && (
                    <div className="mt-2 flex flex-wrap items-center gap-2">
                        <Chip size="sm" variant="soft" color="warning">Interrupted</Chip>
                        {error && <span className="text-sm text-foreground-500">{error.description}</span>}
                        {canRetry && (
                            <Button size="sm" variant="secondary" startContent={<RotateCw className="h-3.5 w-3.5"/>} onPress={onRetry}>
                                Retry
                            </Button>
                        )}
                    </div>
                )}
            </Surface>
        </div>
    );
}
```

- [ ] **Step 4: Verify**

Run: `npx tsc --noEmit && npm run lint && npm run lint:design`
Expected: exit 0. (If `Chip`/`Spinner` prop names differ in HeroUI v3.2, follow the compiler — `UserMenu.tsx` already uses `<Chip size="sm" variant="soft" color="warning">`.)

- [ ] **Step 5: Commit**

```bash
git add src/components/chat/ChatGuestBanner.tsx src/components/chat/RatingButtons.tsx src/components/chat/MessageBubble.tsx
git commit -m "feat(webapp): add chat message bubbles, rating buttons and guest banner"
```

---

### Task 19: `MessageList`, `TopicHeader`, `ChatWindow`, `/chat/[topicId]`  — **Model: Sonnet**

**Files:** Create `webapp/src/lib/hooks/useStickToBottom.ts`, `webapp/src/components/chat/MessageList.tsx`, `TopicHeader.tsx`, `ChatWindow.tsx`, `webapp/src/app/(main)/chat/[topicId]/page.tsx`.

- [ ] **Step 1: `useStickToBottom.ts`**

```ts
import {useCallback, useEffect, useRef} from "react";
import {isNearBottom} from "@/lib/chat/scroll";

/** Auto-scrolls a container to the bottom on `dep` changes, but only while the user is already near the bottom. */
export function useStickToBottom(dep: unknown) {
    const ref = useRef<HTMLDivElement>(null);
    const stick = useRef(true);

    const onScroll = useCallback(() => {
        const el = ref.current;
        if (el) stick.current = isNearBottom(el);
    }, []);
    const forceStick = useCallback(() => { stick.current = true; }, []);

    useEffect(() => {
        const el = ref.current;
        if (el && stick.current) el.scrollTop = el.scrollHeight;
    }, [dep]);

    return {ref, onScroll, forceStick};
}
```

- [ ] **Step 2: `MessageList.tsx`**

```tsx
'use client';

import {useEffect} from "react";
import {AssistantDraft, AssistantMessage, UserBubble} from "@/components/chat/MessageBubble";
import {useChatStore} from "@/lib/hooks/useChatStore";
import {useStickToBottom} from "@/lib/hooks/useStickToBottom";
import {buildTurns} from "@/lib/chat/turns";
import type {ChatMessage, ChatModel} from "@/lib/types/chat";

export default function MessageList({topicId, messages, models, onRegenerate}: {
    topicId: string;
    messages: ChatMessage[];
    models: ChatModel[];
    onRegenerate: (userMessageId: string) => void;
}) {
    const draft = useChatStore();
    const turns = buildTurns(messages);
    const modelNames = Object.fromEntries(models.map(m => [m.id, m.displayName]));

    const persisted = (id: string | null) => !!id && messages.some(m => m.id === id);
    const draftVisible = draft.draftActive && draft.topicId === topicId && !persisted(draft.assistantMessageId);
    const streaming = draft.status === "streaming";

    const {ref, onScroll, forceStick} = useStickToBottom(`${messages.length}:${draftVisible}:${draft.text.length}`);
    useEffect(() => { if (draft.streamId) forceStick(); }, [draft.streamId, forceStick]);

    const showsDraftFor = (userId: string) =>
        draftVisible && (draft.regenerateOf ? draft.regenerateOf === userId : draft.userMessageId === userId);

    const draftNode = (
        <AssistantDraft
            text={draft.text}
            waitingFirstDelta={draft.waitingFirstDelta}
            interrupted={draft.outcome === "interrupted"}
            error={draft.error}
            canRetry={!!draft.userMessageId && !streaming}
            onRetry={() => draft.userMessageId && onRegenerate(draft.userMessageId)}
        />
    );

    // Optimistic turn: the user message has not been persisted/echoed back by the server yet.
    const optimisticUser = draftVisible && !draft.regenerateOf && draft.userText !== "" &&
        !turns.some(t => t.user.id === draft.userMessageId);

    return (
        <div ref={ref} onScroll={onScroll} className="min-h-0 flex-1 overflow-y-auto">
            <div className="mx-auto flex w-full max-w-3xl flex-col gap-5 px-4 py-6">
                {turns.length === 0 && !optimisticUser && (
                    <p className="py-16 text-center text-foreground-400">Send a message to start the conversation.</p>
                )}
                {turns.map((turn, i) => (
                    <div key={turn.user.id} className="flex flex-col gap-3">
                        <UserBubble text={turn.user.content}/>
                        {showsDraftFor(turn.user.id) ? draftNode : turn.variants.length > 0 && (
                            <AssistantMessage
                                userMessageId={turn.user.id}
                                variants={turn.variants}
                                modelNames={modelNames}
                                canRegenerate={i === turns.length - 1 && !streaming}
                                onRegenerate={onRegenerate}
                            />
                        )}
                    </div>
                ))}
                {optimisticUser && (
                    <div className="flex flex-col gap-3">
                        <UserBubble text={draft.userText}/>
                        {draftNode}
                    </div>
                )}
            </div>
        </div>
    );
}
```

(`useChatStore()` without a selector re-renders on every delta — intended here, only this component consumes the full state.)

- [ ] **Step 3: `TopicHeader.tsx`** (title + inline rename + model select)

```tsx
'use client';

import {useState} from "react";
import {Check, Pencil} from "lucide-react";
import {TextInput} from "@/components/ui/Field";
import ModelSelect from "@/components/chat/ModelSelect";
import {updateTopic} from "@/lib/actions/chat-actions";
import {errorToast} from "@/lib/toast";
import type {ChatModel} from "@/lib/types/chat";

export default function TopicHeader({topicId, title, models, modelId, onModelChange}: {
    topicId: string;
    title: string;
    models: ChatModel[];
    modelId: string;
    onModelChange: (id: string) => void;
}) {
    const [editing, setEditing] = useState(false);
    const [draft, setDraft] = useState(title);

    async function save() {
        const next = draft.trim();
        setEditing(false);
        if (!next || next === title) return;
        const {error} = await updateTopic(topicId, {title: next});
        if (error) errorToast(error);
    }

    return (
        <header className="flex items-center justify-between gap-3 px-4 py-2">
            {editing ? (
                <div className="flex min-w-0 flex-1 items-center gap-2">
                    <TextInput aria-label="Topic title" value={draft} onValueChange={setDraft} autoFocus
                        onKeyDown={(e) => { if (e.key === "Enter") void save(); if (e.key === "Escape") setEditing(false); }}/>
                    <button type="button" aria-label="Save title" onClick={save} className="rounded-lg p-1.5 text-foreground-500 hover:bg-content3">
                        <Check className="h-4 w-4"/>
                    </button>
                </div>
            ) : (
                <h1 className="flex min-w-0 items-center gap-2 text-lg font-semibold text-foreground-800">
                    <span className="truncate">{title}</span>
                    <button type="button" aria-label="Rename chat" onClick={() => { setDraft(title); setEditing(true); }}
                        className="rounded-lg p-1.5 text-foreground-400 hover:bg-content3 hover:text-foreground-700">
                        <Pencil className="h-4 w-4"/>
                    </button>
                </h1>
            )}
            <ModelSelect models={models} value={modelId} onChange={onModelChange} className="w-56 shrink-0"/>
        </header>
    );
}
```

- [ ] **Step 4: `ChatWindow.tsx`**

```tsx
'use client';

import {useEffect, useState} from "react";
import Composer from "@/components/chat/Composer";
import ChatGuestBanner from "@/components/chat/ChatGuestBanner";
import MessageList from "@/components/chat/MessageList";
import TopicHeader from "@/components/chat/TopicHeader";
import {updateTopic} from "@/lib/actions/chat-actions";
import {useChatStore} from "@/lib/hooks/useChatStore";
import {useChatStream} from "@/lib/hooks/useChatStream";
import {readStoredModel, resolveModelId, writeStoredModel} from "@/lib/chat/model-select";
import type {ChatMessage, ChatModel, ChatTopic} from "@/lib/types/chat";

export default function ChatWindow({topic, models, messages}: {topic: ChatTopic; models: ChatModel[]; messages: ChatMessage[]}) {
    const topicId = topic.id;
    const {send, regenerate, stop} = useChatStream(topicId);
    const status = useChatStore(s => s.status);
    const error = useChatStore(s => (s.topicId === topicId ? s.error : null));
    const draftAssistantId = useChatStore(s => (s.topicId === topicId && s.draftActive ? s.assistantMessageId : null));

    const [modelId, setModelId] = useState(() =>
        resolveModelId({models, topicDefaultId: topic.defaultModelId, stored: readStoredModel()}) ?? "");
    const [seed, setSeed] = useState({text: "", nonce: 0});

    // Persisted copy arrived (after router.refresh): drop the optimistic draft.
    useEffect(() => {
        if (draftAssistantId && status !== "streaming" && messages.some(m => m.id === draftAssistantId)) {
            useChatStore.getState().dispatch({type: "reset"});
        }
    }, [draftAssistantId, status, messages]);

    // First message of a freshly created topic is handed over by /chat. The timeout keeps React
    // StrictMode's mount → unmount → mount from starting (and then aborting) the stream twice.
    useEffect(() => {
        const timer = setTimeout(() => {
            const pending = useChatStore.getState().takePendingStart(topicId);
            if (!pending) return;
            void send(pending.content, pending.modelId, {isFirstExchange: true}).then(({started}) => {
                if (!started) setSeed(s => ({text: pending.content, nonce: s.nonce + 1})); // spec §5.4: keep the text
            });
        }, 0);
        return () => clearTimeout(timer);
    }, [topicId, send]);

    function onModelChange(id: string) {
        setModelId(id);
        writeStoredModel(id);
        void updateTopic(topicId, {defaultModelId: id}); // persisted per topic (DefaultModelId)
    }

    return (
        <div className="flex h-full min-h-0 flex-col">
            <TopicHeader topicId={topicId} title={topic.title} models={models} modelId={modelId} onModelChange={onModelChange}/>
            <MessageList
                topicId={topicId}
                messages={messages}
                models={models}
                onRegenerate={(userMessageId) => void regenerate(userMessageId, modelId)}
            />
            <div className="mx-auto w-full max-w-3xl space-y-3 px-4 pb-4">
                {error?.kind === "guest" && <ChatGuestBanner/>}
                <Composer
                    key={seed.nonce}
                    initialText={seed.text}
                    models={models}
                    modelId={modelId}
                    onModelChange={onModelChange}
                    isStreaming={status === "streaming"}
                    onStop={stop}
                    onSend={(text, clear) => void send(text, modelId, {onAccepted: clear, isFirstExchange: messages.length === 0})}
                />
            </div>
        </div>
    );
}
```

Note: the model picker appears in both `TopicHeader` (spec §5.1 wireframe) and `Composer` (spec §5.2 "composer with model picker"); both bind to the same `modelId` state.

- [ ] **Step 5: `src/app/(main)/chat/[topicId]/page.tsx`**

```tsx
import {notFound} from "next/navigation";
import ChatWindow from "@/components/chat/ChatWindow";
import {getMessages, getTopic, listModels} from "@/lib/actions/chat-actions";
import {guidSchema} from "@/lib/schemas/chat";

export default async function ChatTopicPage({params}: {params: Promise<{topicId: string}>}) {
    const {topicId} = await params;
    if (!guidSchema.safeParse(topicId).success) notFound();

    // fetchClient calls notFound() on a 404 (foreign or deleted topic — spec §3.3 returns 404, not 403).
    const [topic, messages, models] = await Promise.all([getTopic(topicId), getMessages(topicId), listModels()]);
    if (!topic.data || !messages.data) notFound();

    return <ChatWindow key={topicId} topic={topic.data} messages={messages.data} models={models.data ?? []}/>;
}
```

- [ ] **Step 6: Verify**

Run: `npx tsc --noEmit && npm run lint && npm run lint:design && npx vitest run`
Expected: `tsc`, `lint`, `lint:design` exit 0; full vitest suite passes (all earlier tests + pre-existing ones).

- [ ] **Step 7: Commit**

```bash
git add src/lib/hooks/useStickToBottom.ts src/components/chat/MessageList.tsx src/components/chat/TopicHeader.tsx src/components/chat/ChatWindow.tsx "src/app/(main)/chat/[topicId]/page.tsx"
git commit -m "feat(webapp): add chat window, message list and topic route"
```

---

### Task 20: STYLE.md note  — **Model: Haiku**

**Files:** Modify `webapp/STYLE.md` (append at the end of §7 "Component Patterns", or the closest equivalent section).

- [ ] **Step 1: Add this subsection**

```markdown
### Chat surfaces

- Sidebar column = `Surface level={1} variant="flat" rounded={false}`; the active topic row is `bg-content3 shadow-raise-sm`; hover is `hover:bg-content2`.
- User bubble = `Surface level={3}`; assistant bubble = `Surface level={2}`; fenced code = `Surface level={3} variant="sunken"`.
- Composer = `Surface level={2}` (raised). No borders between tonal levels.
- Syntax colours are mapped to theme tokens in `globals.css` (`.hljs-*`); never import a highlight.js theme with hex colours.
```

- [ ] **Step 2: Commit**

```bash
git add STYLE.md
git commit -m "docs(webapp): document chat surface levels"
```

---

### Task 21: Final verification and manual browser pass  — **Model: Haiku** (runs commands and reports; a Sonnet reviewer signs off)

- [ ] **Step 1: Automated checks (report the real output)**

```bash
cd /Users/vmelnichenko/personal/overflow-phase2/webapp
npx vitest run
npx tsc --noEmit
npm run lint
npm run lint:design
npm run build
cd .. && dotnet build Overflow.ChatService && dotnet test tests/Overflow.ChatService.Tests
```
Expected: vitest all green (new suites: schemas 11, sse 7, errors 9, stream-client 6, streamReducer 10, helpers 9, proxy-helpers 2); `tsc`/`lint`/`lint:design` exit 0; `next build` succeeds and lists `/chat`, `/chat/[topicId]`, `/api/chat/[topicId]/stream`, `/api/chat/[topicId]/regenerate/[userMessageId]`; dotnet build OK; ChatService tests pass (**flag Docker-gated tests as skipped if Docker is unavailable**).

- [ ] **Step 2: Manual pass** (Aspire running with Ollama; webapp at `http://localhost:3000`; sign in with a **non-guest** account — use the built-in browser pane; if no such account/Ollama model is available say so explicitly and list which items below were not verified). Check in **light and dark**, desktop and mobile width (375 px):

1. Nav shows "Chat"; `/chat` loads full-height, no right sidebar, no page scroll.
2. Guest session → visiting `/chat` redirects to `/profiles/{id}?reason=chat`. Signed-out → `/auth-gate`.
3. Type a message at `/chat` → URL becomes `/chat/{id}`, user bubble appears immediately, "Model is loading…" shows until the first token, tokens stream, markdown + code block with highlighting + working copy button render; after `done` the persisted message replaces the draft with no flicker; the sidebar title changes from "New chat" to an auto-title within ~15 s.
4. Stop mid-stream → partial text stays with a "Stopped" chip; Network tab shows the stream request cancelled. Send during streaming is impossible (button is Stop).
5. Regenerate → new variant, `‹ 2/2 ›` switcher works; switch model in the picker and regenerate → answer uses the other model's name label.
6. Rating 👍/👎 toggles and persists across reload.
7. Sidebar: pin/unpin (moves to Pinned), rename (Enter saves, Esc cancels), delete (confirm dialog; deleting the open topic returns to `/chat`), search (300 ms debounce; finds by title and message content), infinite scroll once > 30 topics (seed via repeated create if desired).
8. Errors: second tab sending while the first generates → 409 toast and composer text kept; exceed the rate limit (temporarily set `Chat__MessagesPerMinute=1` in AppHost env) → 429 toast with "Try again in N seconds"; stop Ollama mid-stream → partial text + "Interrupted" + Retry; open another user's/unknown topic URL → not-found page.
9. Mobile: menu button opens the drawer, picking a topic closes it.
10. Light theme: bubbles/cards read as tonal levels without borders (Phase 0 ladder).
11. **SSE-specific:** confirm tokens arrive incrementally (not in one burst) through the Next dev server; if they arrive in one burst, check for response buffering in the route handler / gateway and report.
12. **Wire-format check:** in DevTools confirm SSE payload keys are camelCase (`userMessageId`, `text`, `usage.promptTokens`). If any event is dropped by `parseChatStreamEvent`, fix the schema in Task 3's file and add a regression test.

- [ ] **Step 3: Report** the output of Step 1 verbatim (trimmed) and the checklist results (done / not verified + reason). No commit.

---

## Phase 2 done when

- `/chat` and `/chat/[topicId]` work end to end against the real ChatService: create topic, stream tokens, Stop, regenerate with variants + `‹ n/m ›`, model switch, rating, auto-title appears, markdown + highlighted code with copy, sanitised (no raw HTML).
- Sidebar: pinned section, date groups, infinite scroll, debounced search (title + content), pin/rename/delete with confirmation; mobile drawer.
- Errors per spec §5.4: 403 → upgrade CTA (guests are also redirected by `proxy.ts`), 404 → not-found, 409/429 → toasts with composer text preserved, mid-stream error/network drop → partial text + "Interrupted" + Retry.
- `proxy.ts` protects `/chat*` and redirects guests; "Chat" nav entry present; right sidebar hidden in chat.
- `npx vitest run`, `npx tsc --noEmit`, `npm run lint`, `npm run lint:design`, `npm run build` all green; ChatService build + tests green (Docker-gated tests explicitly reported if skipped).
- No hex colours introduced; all cards use `Surface`; Q&A code and routes untouched.
- Manual browser pass (Task 21) completed or the unverified items are listed explicitly.
- One PR into `development` (branch `feature/chat-phase-2-webapp-chat-ui`), commit messages without AI trailers.

## Self-review notes (spec coverage)

| Spec requirement | Task |
|---|---|
| §5.1 routes `/chat`, `/chat/[topicId]`, `chat/layout.tsx` two-column inside `LayoutShell` without right sidebar | 11, 16, 17, 19 |
| §5.2 `TopicSidebar` (pinned, date groups, infinite scroll, ⋯ menu, ConfirmDeleteDialog, debounced search, Drawer on mobile) | 8, 15, 16 |
| §5.2 `ChatWindow/MessageList/MessageBubble/Composer/ModelSelect`, markdown + gfm + highlight + copy, auto-scroll at bottom only, ➤→■, "model is loading" | 13, 14, 18, 19 |
| §3.4 browser fetch → Next route handler with JWT, unbuffered, forwards `request.signal` | 10 |
| §5.3 server actions + `fetchClient` + revalidate; `useChatStream` (fetch + SSE parser + AbortController, idle/streaming/error); zustand `useChatStore`; `router.refresh()` after `done`; zod schemas; selected model per topic + localStorage | 3–7, 9, 12, 14, 19 |
| §5.4 pre-stream 403/404/409/429 toast + text preserved; mid-stream error/drop → partial + badge + Retry | 5, 6, 12, 14, 18, 19 |
| §3.3 regenerate (`‹ n/m ›`, latest only), rating, search | 8, 18, 19 |
| D6 guests → upgrade; `proxy.ts` update; nav entry | 11, 18 |
| §8 webapp unit tests (SSE parser, stream logic) + `lint:design` | 3–8, 10, 21 |
| Gap found: no single-topic read endpoint | 1 |
