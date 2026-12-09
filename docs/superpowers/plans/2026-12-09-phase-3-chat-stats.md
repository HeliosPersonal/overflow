# Phase 3 — Chat Statistics (StatsService + profile / admin / sidebar UI) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn the four chat events published by ChatService into Marten statistics documents, expose them through authenticated/anonymous StatsService endpoints, and surface them in the webapp (profile totals + heatmap + favourite model, `/admin/stats` charts + per-model table, "Popular models this week" sidebar widget).

**Architecture:** Wolverine handlers append `ChatMessageCompleted` / `ChatTopicCreated` / `ChatTopicDeleted` / `ChatMessageRated` to the Marten event stream whose id is the userId. One inline `EventProjection` (`ChatStatsProjection`) maintains four document types by delegating to a **pure** `ChatStatsApplier` (unit-tested without a database). Read endpoints use CommandFlow queries over thin pure aggregators (`ChatStatsAggregator`, `LatencyHistogram`) so p50/p95, favourite model, zero-filling and rating semantics are all unit-tested. Because inline projections do load-modify-store, intake is serialised across pods by a Postgres advisory lock (`StatsWriteGate`). The webapp consumes the endpoints via server actions + zod schemas; pure helpers (heatmap grid, formatters) are Vitest-tested; charts use Recharts coloured with CSS-variable tokens only.

**Tech Stack:** .NET 11, Marten 9 (events + inline projections + documents), Wolverine/RabbitMQ, CommandFlow, FusionCache (Redis), Keycloak JWT; Next.js 16, React 19, HeroUI v3, Tailwind 4, zod 4, Vitest, **Recharts (new dependency)**; xUnit + Testcontainers.PostgreSql.

**Spec:** `docs/superpowers/specs/2026-12-09-chat-rework-design.md` §3.7, §4, §5.5, §8, §9.
**Roadmap / execution model:** `docs/superpowers/plans/2026-12-09-chat-rework-roadmap.md` — Sonnet max, Haiku for mechanical tasks. Each task below names its model. If a Haiku task fails twice, re-dispatch it on Sonnet.

---

## Conventions for every task

- Worktree: `/Users/vmelnichenko/personal/overflow-phase3`, branch `feature/chat-phase-3-chat-stats`. All commands run from that directory unless stated.
- Package versions only in `Directory.Packages.props`. No hex colours in the webapp (use `var(--token)` / Tailwind token classes). No AI attribution trailers in commit messages.
- Logger fakes in tests: `FakeLogger<T>` from `Microsoft.Extensions.Diagnostics.Testing`, asserted through `.Collector`.
- Docker-gated tests use `[DockerFact]` (skipped and *reported as skipped* when Docker is unavailable, or when `SKIP_DOCKER_TESTS=1`). The implementer MUST state in the task report how many tests were skipped.
- Before claiming a task done: run the build and the listed tests and paste the real output.

## Access blockers (checked up front)

| Resource | Needed for | Status |
|---|---|---|
| Docker (Testcontainers Postgres) | Marten integration tests (Tasks 5, 6, 7, 9) | Needed locally; tests skip (flagged) without it |
| Keycloak / RabbitMQ / Redis / Ollama via Aspire | optional manual verification (Task 17) | Optional; Phase 1 ChatService must be publishing events |
| Jira, Confluence, Nexus, Azure | not needed | — |

## What already exists (verified against the code)

- Contracts (Phase 1): `Overflow.Contracts/ChatMessageCompleted.cs`, `ChatMessageRated.cs`, `ChatTopicCreated.cs`, `ChatTopicDeleted.cs`, `ChatEnums.cs` (`ChatMessageStatus { Completed, Stopped, Failed }`, `ChatRating { Up, Down }`).
- **What ChatService really populates** (`Overflow.ChatService/Features/Messages/Generation/GenerationRunner.cs`, `RateMessage.cs`): `ChatMessageCompleted` is published for **every** generation outcome incl. `Failed` (token counts are provider usage or `chars/4` estimates, `TokensEstimated` flags that); `LatencyMs` always set; `TtftMs` is `null` when no token arrived; `Completed` is UTC. `ChatMessageRated.ModelId` is `message.ModelId ?? ""` (can be empty string); `Previous`/`Current` are nullable. A reply with empty content and `Failed` status is **not** stored as a message but the event is still published.
- StatsService today: `Program.cs` has **no auth** (`UseAuthentication` absent), Marten with `StreamIdentity.AsString`, inline `TrendingTagsProjection` / `TopUsersProjection` (Q&A; leave alone), `StatsController` (`/stats/trending-tags`, `/stats/top-users`, anonymous), `UserDeletedHandler` (only invalidates a cache tag), FusionCache+Redis (`AddFusionCacheWithRedis`, config `FusionCache:DurationSeconds=300`), `KeycloakOptions` already present in `appsettings.json`, `.Staging.json`, `.Production.json`.
- Auth helpers: `Overflow.Common/CommonExtensions/AuthExtensions.cs` (`AddKeyCloakAuthentication`, maps `realm_access.roles` → `ClaimTypes.Role`), `KeycloakConfigurationExtensions.cs` (`ConfigureKeycloakFromSettings`), `ClaimsPrincipalExtensions.GetRequiredUserId()`. Admin pattern: `[Authorize(Roles = "admin")]` (`Overflow.ProfileService/Controllers/AdminController.cs`).
- Infra: `Overflow.AppHost/AppHost.cs` `statService` has **no** `.WithReference(keycloak)`; YARP route `/stats/{**catch-all}` already exists and forwards the `Authorization` header untouched; `k8s/base/stats-svc/deployment.yaml` uses the same env wiring as the other auth services (config/secrets come from `overflow-infra-config` + Infisical + `appsettings.{Env}.json`), and the staging/production `/api/stats` ingress already rewrites to `/stats`. **No k8s change is required** (verified in Task 10).
- Tests: `tests/Overflow.ChatService.Tests` (Infrastructure/`DockerFactAttribute.cs`, `PostgresFixture.cs`, collection fixtures, `Unit/`, `Integration/`). We mirror that layout in a new `tests/Overflow.StatsService.Tests`. CI runs `dotnet test Overflow.slnx` so a new project in `Overflow.slnx` is picked up automatically.
- Webapp: server actions in `webapp/src/lib/actions/*` via `fetchClient` (returns `{data, error}`); profile page `src/app/(main)/profiles/[id]/{page,ProfileDetailed}.tsx` (shows `Reputation score`); admin `src/app/(main)/admin/{layout,AdminNav}.tsx` (tabs Users, Tags); `src/components/RightSidebar.tsx` (renders `TrendingTags` + `TopUsers`, shown on `/questions*`, `/tags*`, `/profiles`); `src/components/ui/Surface.tsx` (`level 1|2|3`, `variant raised|sunken|flat`, no border); `npm run lint:design` (hex-in-class, `bg-content*` + neutral border, `bg-content1` as canvas); theme CSS variables `--primary`, `--secondary`, `--success`, `--warning`, `--danger`, `--divider`, `--content1..4`, `--foreground-50..900` (generated in `src/lib/theme/css.ts`). **Recharts is not installed.** `vitest` is configured (`include: src/**/*.test.{ts,tsx}`, node environment).

## Decisions and spec ambiguities resolved

| # | Question | Decision |
|---|---|---|
| A1 | Which events count as a "message"? | `Messages` in `UserDailyChatStats` / `GlobalDailyStats` = assistant replies with status `Completed` or `Stopped` (a reply the user can see). `Failed` events still add **tokens** and a `Failed` counter in `ModelDailyStats`, but not `Messages` and not `ByModel`. Error rate = `Failed / (Completed+Stopped+Failed)` per model. |
| A2 | Which events feed latency / TTFT histograms? | Only `Completed` events (a `Stopped` reply is truncated by the user, `Failed` is dominated by timeouts). TTFT only when `TtftMs != null`. |
| A3 | Which day does a rating belong to? | The day of the **rating** (`Rated`), not of the message. Day buckets can therefore be negative (e.g. `Up → null` on a later day = −1). Admin queries sum over the window and clamp `Up`/`Down` at `>= 0`. |
| A4 | `ModelId` empty on a rating | Normalised to `"unknown"` (`ChatStatsIds.ModelKey`). |
| A5 | Percentiles | Fixed upper bounds (ms) `250, 500, 1000, 2000, 4000, 8000, 15000, 30000, 60000, 120000, 300000` + overflow bucket. Percentile = nearest-rank target bucket, linear interpolation inside it; overflow bucket returns its lower bound (300 000). Approximate by design (spec §4.4: exact percentiles out of scope). |
| A6 | Public stats cache | The repo has FusionCache+Redis (StatsService already uses it) → `/stats/chat/public` uses `IFusionCache.GetOrSetAsync` with the configured 300 s duration (= 5 min). **No** event-driven invalidation (would defeat the TTL); staleness ≤ 5 min is the contract. |
| A7 | Who may call `/stats/me`? | `[Authorize]` (any signed-in user, incl. guests who simply get zeros). It returns **only the caller's** data. Consequently the profile page shows chat stats **only on the viewer's own profile**; other people's profiles show "Chat activity is private" (chats are private, spec D5 "personal"). |
| A8 | `ProfileService` source of truth | Unchanged: display name, avatar, description still come from ProfileService. Stats never store or return display names. Only the *reputation display* is removed from the profile UI; the `reputation` field stays in the API/type until Phase 4 deletes it. |
| A9 | Concurrency of inline projections | Load-modify-store loses updates under concurrency (two pods / parallel handlers). Fix: `StatsWriteGate` = Postgres session-level advisory lock held on a dedicated connection around "append + SaveChanges". Throughput is serialised (fine for chat volume); documented trade-off. |
| A10 | Duplicate delivery (at-least-once RabbitMQ) | Not de-duplicated (would need a processed-message table). Accepted, listed as a risk; deliberately out of scope. |
| A11 | `ChatTopicDeleted` | Appended to the stream (spec §4.1) but no projection reads it (YAGNI: "topics created" is cumulative activity, not current count). |
| A12 | Where does the sidebar widget live? | New `src/components/PopularModels.tsx`; `LayoutShell.tsx` is **not touched** (Phase 2 edits it). The only shared-file edit is a 2-line addition to `RightSidebar.tsx`. Phase 4 decides sidebar visibility rules after Q&A removal (note left in Task 16). |
| A13 | Q&A-era stats consumers | `StatsController`, `TrendingTagsProjection`, `TopUsersProjection`, `TopUsers.tsx`, `TrendingTags.tsx`, `getTopUsers` are untouched (Phase 4 removes them). `/stats/trending-tags` and `/stats/top-users` stay anonymous. |
| A14 | CLAUDE.md "Search/Stats skip auth" | The sentence becomes false in this phase, but docs are Phase 4's job (spec §2 "Changed"); to avoid merge conflicts only `Overflow.StatsService/README.md` is updated here, and Phase 4 is reminded in the Phase 3 done-checklist. |
| A15 | Model display names | Stats store/return raw model ids (e.g. `qwen3.5:4b`); the UI shows ids as-is. Mapping to `DisplayName` via `/chats/models` is Phase 2's registry and not needed here. |

## File structure

### Backend (create unless noted)

| File | Responsibility |
|---|---|
| `Overflow.StatsService/Models/ChatStatsIds.cs` | Id formats, UTC-day helper, model-key normalisation |
| `Overflow.StatsService/Models/UserDailyChatStats.cs` | Per-user/day document |
| `Overflow.StatsService/Models/ModelDailyStats.cs` | Per-model/day document (counters + histograms + ratings) |
| `Overflow.StatsService/Models/DailyActiveUser.cs` | DAU marker document |
| `Overflow.StatsService/Models/GlobalDailyStats.cs` | Per-day totals |
| `Overflow.StatsService/Features/Chat/LatencyHistogram.cs` | Bucket bounds, bucket lookup, merge, percentile (pure) |
| `Overflow.StatsService/Features/Chat/ChatStatsApplier.cs` | Event → document mutation (pure) |
| `Overflow.StatsService/Features/Chat/ChatStatsDtos.cs` | Response records |
| `Overflow.StatsService/Features/Chat/ChatStatsAggregator.cs` | Docs → response DTOs (pure), `DaysWindow` |
| `Overflow.StatsService/Features/Chat/Queries/ChatStatsQueries.cs` | 4 CommandFlow queries + handlers |
| `Overflow.StatsService/Projections/ChatStatsProjection.cs` | Marten inline `EventProjection` |
| `Overflow.StatsService/Extensions/ChatStatsMartenExtensions.cs` | `StoreOptions.ConfigureChatStats()` (event types, indexes, projection) — shared by `Program` and tests |
| `Overflow.StatsService/Infrastructure/StatsWriteGate.cs` | Advisory-lock gate |
| `Overflow.StatsService/MessageHandlers/ChatEventsHandler.cs` | 4 Wolverine handlers (append to stream) |
| `Overflow.StatsService/Controllers/ChatStatsController.cs` | `/stats/chat/public`, `/stats/me`, `/stats/admin/*` |
| Modify `Overflow.StatsService/MessageHandlers/UserDeletedHandler.cs` | Chat data cleanup |
| Modify `Overflow.StatsService/Program.cs` | Auth, Marten config, gate, TimeProvider |
| Modify `Overflow.Common/CacheConstants.cs` | `CacheKeys.ChatPublic`, `CacheTags.ChatPublic` |
| Modify `Overflow.AppHost/AppHost.cs` | `stat-svc` references/waits for Keycloak |
| Modify `Overflow.StatsService/README.md` | Document new endpoints/auth/events |
| Modify `Overflow.slnx` | Add test project |
| `tests/Overflow.StatsService.Tests/Overflow.StatsService.Tests.csproj`, `Usings.cs` | Test project |
| `tests/Overflow.StatsService.Tests/Infrastructure/{DockerFactAttribute,MartenFixture,FixedTimeProvider,TestEvents}.cs` | Test infra |
| `tests/Overflow.StatsService.Tests/Unit/{LatencyHistogramTests,ChatStatsApplierTests,ChatStatsAggregatorTests,DaysWindowTests,ChatStatsControllerAuthTests}.cs` | Unit tests |
| `tests/Overflow.StatsService.Tests/Integration/{ChatStatsProjectionTests,StatsWriteGateTests,ChatEventsHandlerTests,UserDeletedHandlerTests,ChatStatsQueryTests}.cs` | Docker-gated tests |

### Webapp (create unless noted)

| File | Responsibility |
|---|---|
| Modify `webapp/package.json` (+lockfile) | add `recharts` |
| `webapp/src/lib/schemas/chat-stats.ts` | zod schemas + inferred types for all four endpoints |
| `webapp/src/lib/stats/parse.ts` | `parseStatsResponse` (validate `FetchResponse` with zod) |
| `webapp/src/lib/stats/heatmap.ts` | `buildHeatmap` grid + intensity levels (pure) |
| `webapp/src/lib/stats/format.ts` | `formatCompact`, `formatMs`, `formatPercent` |
| `webapp/src/lib/stats/chartColors.ts` | CSS-variable colour tokens for Recharts |
| `webapp/src/lib/actions/stats-actions.ts` | `getMyChatStats`, `getPublicChatStats`, `getAdminOverview`, `getAdminModels` |
| `webapp/src/app/(main)/profiles/[id]/ProfileChatStats.tsx` | Totals tiles + favourite model + heatmap (server component) |
| `webapp/src/app/(main)/profiles/[id]/ActivityHeatmap.tsx` | Heatmap grid renderer |
| Modify `webapp/src/app/(main)/profiles/[id]/ProfileDetailed.tsx` and `page.tsx` | Replace reputation with stats slot |
| `webapp/src/app/(main)/admin/stats/page.tsx` | Admin stats page |
| `webapp/src/app/(main)/admin/stats/StatsCharts.tsx` | Recharts client component |
| `webapp/src/app/(main)/admin/stats/ModelsTable.tsx` | Per-model table |
| `webapp/src/app/(main)/admin/stats/DaysFilter.tsx` | 7/30/90 day links |
| Modify `webapp/src/app/(main)/admin/AdminNav.tsx` | `Stats` tab |
| `webapp/src/components/PopularModels.tsx` | Sidebar widget |
| Modify `webapp/src/components/RightSidebar.tsx` | Render the widget |
| Tests: `webapp/src/lib/schemas/chat-stats.test.ts`, `webapp/src/lib/stats/{parse,heatmap,format}.test.ts` | Vitest |

---

# Part A — Backend

### Task 1: Test project scaffold (Model: Haiku)

**Files:**
- Create: `tests/Overflow.StatsService.Tests/Overflow.StatsService.Tests.csproj`
- Create: `tests/Overflow.StatsService.Tests/Usings.cs`
- Create: `tests/Overflow.StatsService.Tests/Infrastructure/DockerFactAttribute.cs`
- Create: `tests/Overflow.StatsService.Tests/Infrastructure/TestEvents.cs`
- Create: `tests/Overflow.StatsService.Tests/Unit/SmokeTests.cs` (deleted in Task 3)
- Modify: `Overflow.slnx`

- [ ] **Step 1: Create the csproj**

```xml
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <IsPackable>false</IsPackable>
        <IsTestProject>true</IsTestProject>
    </PropertyGroup>

    <ItemGroup>
        <PackageReference Include="Microsoft.NET.Test.Sdk"/>
        <PackageReference Include="xunit"/>
        <PackageReference Include="xunit.runner.visualstudio"/>
        <PackageReference Include="Testcontainers.PostgreSql"/>
        <PackageReference Include="Microsoft.Extensions.Diagnostics.Testing"/>
    </ItemGroup>

    <ItemGroup>
        <ProjectReference Include="..\..\Overflow.StatsService\Overflow.StatsService.csproj"/>
    </ItemGroup>
</Project>
```

- [ ] **Step 2: Create `Usings.cs`**

```csharp
global using Xunit;
```

- [ ] **Step 3: Create `Infrastructure/DockerFactAttribute.cs`** (same behaviour as the ChatService tests' copy)

```csharp
using System.Diagnostics;

namespace Overflow.StatsService.Tests.Infrastructure;

/// <summary>A [Fact] that is skipped (and reported as skipped) when Docker is unavailable.</summary>
public sealed class DockerFactAttribute : FactAttribute
{
    public DockerFactAttribute()
    {
        if (!DockerAvailability.IsAvailable)
        {
            Skip = "Docker is not available: integration test skipped";
        }
    }
}

public static class DockerAvailability
{
    public static readonly bool IsAvailable = Check();

    private static bool Check()
    {
        if (Environment.GetEnvironmentVariable("SKIP_DOCKER_TESTS") == "1")
        {
            return false;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo("docker", "info")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null)
            {
                return false;
            }

            process.WaitForExit(10_000);
            return process.HasExited && process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
```

- [ ] **Step 4: Create `Infrastructure/TestEvents.cs`**

```csharp
using Overflow.Contracts;

namespace Overflow.StatsService.Tests.Infrastructure;

/// <summary>Builders for chat events with sensible defaults (UTC 2031-01-05 10:00).</summary>
public static class TestEvents
{
    public static readonly DateTime DefaultAt = new(2031, 1, 5, 10, 0, 0, DateTimeKind.Utc);

    public static ChatMessageCompleted Completed(
        string user = "u1", string model = "m1",
        ChatMessageStatus status = ChatMessageStatus.Completed,
        int prompt = 10, int completion = 20, int latencyMs = 1200, int? ttftMs = 300,
        DateTime? at = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), user, model, status, prompt, completion,
            TokensEstimated: false, latencyMs, ttftMs, IsRegenerate: false, IsFirstExchange: false,
            at ?? DefaultAt);

    public static ChatMessageRated Rated(
        ChatRating? previous, ChatRating? current, string user = "u1", string model = "m1", DateTime? at = null) =>
        new(Guid.NewGuid(), user, model, previous, current, at ?? DefaultAt);

    public static ChatTopicCreated TopicCreated(string user = "u1", string model = "m1", DateTime? at = null) =>
        new(Guid.NewGuid(), user, model, at ?? DefaultAt);

    public static ChatTopicDeleted TopicDeleted(string user = "u1", DateTime? at = null) =>
        new(Guid.NewGuid(), user, at ?? DefaultAt);
}
```

- [ ] **Step 5: Create a temporary smoke test** `Unit/SmokeTests.cs`

```csharp
namespace Overflow.StatsService.Tests.Unit;

public class SmokeTests
{
    [Fact]
    public void Builders_ProduceUtcEvents() =>
        Assert.Equal(DateTimeKind.Utc, Infrastructure.TestEvents.Completed().Completed.Kind);
}
```

- [ ] **Step 6: Add the project to `Overflow.slnx`** — inside `<Folder Name="/tests/">` add after the ChatService.Tests line:

```xml
    <Project Path="tests/Overflow.StatsService.Tests/Overflow.StatsService.Tests.csproj" />
```

- [ ] **Step 7: Build and run**

Run: `dotnet test tests/Overflow.StatsService.Tests`
Expected: `Passed!  - Failed: 0, Passed: 1, Skipped: 0`

- [ ] **Step 8: Commit**

```bash
git add tests/Overflow.StatsService.Tests Overflow.slnx
git commit -m "test: scaffold StatsService test project"
```

---

### Task 2: Stats documents and id helpers (Model: Haiku)

**Files:**
- Create: `Overflow.StatsService/Models/ChatStatsIds.cs`
- Create: `Overflow.StatsService/Models/UserDailyChatStats.cs`
- Create: `Overflow.StatsService/Models/ModelDailyStats.cs`
- Create: `Overflow.StatsService/Models/DailyActiveUser.cs`
- Create: `Overflow.StatsService/Models/GlobalDailyStats.cs`
- Create: `Overflow.StatsService/Features/Chat/LatencyHistogram.cs` (constants only here; percentile in Task 3)

- [ ] **Step 1: `Models/ChatStatsIds.cs`**

```csharp
using System.Globalization;

namespace Overflow.StatsService.Models;

/// <summary>Deterministic document ids and day bucketing for chat statistics.</summary>
public static class ChatStatsIds
{
    public const string UnknownModel = "unknown";

    public static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>UTC calendar day of an event timestamp (event DateTimes are UTC; Kind may be Unspecified after serialisation).</summary>
    public static DateOnly DayOf(DateTime utc) => DateOnly.FromDateTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    public static string ModelKey(string? modelId) => string.IsNullOrWhiteSpace(modelId) ? UnknownModel : modelId;

    public static string UserDaily(string userId, DateOnly date) => $"{userId}:{Day(date)}";

    public static string ModelDaily(string modelId, DateOnly date) => $"{ModelKey(modelId)}:{Day(date)}";

    public static string ActiveUser(string userId, DateOnly date) => $"{Day(date)}:{userId}";

    public static string GlobalDaily(DateOnly date) => Day(date);
}
```

- [ ] **Step 2: `Models/UserDailyChatStats.cs`**

```csharp
namespace Overflow.StatsService.Models;

/// <summary>Id = <c>userId:yyyy-MM-dd</c>. Messages = assistant replies that were Completed or Stopped.</summary>
public class UserDailyChatStats
{
    public required string Id { get; set; }
    public required string UserId { get; set; }
    public DateOnly Date { get; set; }
    public int Messages { get; set; }
    public int TopicsCreated { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }

    /// <summary>modelId → reply count (non-failed replies only).</summary>
    public Dictionary<string, int> ByModel { get; set; } = new();
}
```

- [ ] **Step 3: `Models/ModelDailyStats.cs`**

```csharp
using Overflow.StatsService.Features.Chat;

namespace Overflow.StatsService.Models;

/// <summary>Id = <c>modelId:yyyy-MM-dd</c>. Histograms use <see cref="LatencyHistogram.UpperBoundsMs"/> (+ overflow bucket).</summary>
public class ModelDailyStats
{
    public required string Id { get; set; }
    public required string ModelId { get; set; }
    public DateOnly Date { get; set; }

    public int Completed { get; set; }
    public int Stopped { get; set; }
    public int Failed { get; set; }

    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }

    // Latency / TTFT are recorded for Completed replies only.
    public long LatencySumMs { get; set; }
    public int LatencyCount { get; set; }
    public long TtftSumMs { get; set; }
    public int TtftCount { get; set; }
    public int[] LatencyBuckets { get; set; } = LatencyHistogram.Empty();
    public int[] TtftBuckets { get; set; } = LatencyHistogram.Empty();

    // Net rating counters for this *rating day*; may be negative on a single day (see plan decision A3).
    public int Up { get; set; }
    public int Down { get; set; }
}
```

- [ ] **Step 4: `Models/DailyActiveUser.cs`**

```csharp
namespace Overflow.StatsService.Models;

/// <summary>Id = <c>yyyy-MM-dd:userId</c>. DAU for a date = number of these documents.</summary>
public class DailyActiveUser
{
    public required string Id { get; set; }
    public required string UserId { get; set; }
    public DateOnly Date { get; set; }
}
```

- [ ] **Step 5: `Models/GlobalDailyStats.cs`**

```csharp
namespace Overflow.StatsService.Models;

/// <summary>Id = <c>yyyy-MM-dd</c>. No personal data; kept after user deletion.</summary>
public class GlobalDailyStats
{
    public required string Id { get; set; }
    public DateOnly Date { get; set; }
    public int Messages { get; set; }
    public int TopicsCreated { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }
}
```

- [ ] **Step 6: `Features/Chat/LatencyHistogram.cs`** (constants + `Empty`; the rest arrives in Task 3 — `Empty()` is needed now so `ModelDailyStats` compiles)

```csharp
namespace Overflow.StatsService.Features.Chat;

public static class LatencyHistogram
{
    /// <summary>Inclusive upper bounds in ms; bucket <c>i</c> holds values in <c>(bounds[i-1], bounds[i]]</c>; the last bucket is unbounded.</summary>
    public static readonly int[] UpperBoundsMs = [250, 500, 1_000, 2_000, 4_000, 8_000, 15_000, 30_000, 60_000, 120_000, 300_000];

    public static int BucketCount => UpperBoundsMs.Length + 1;

    public static int[] Empty() => new int[BucketCount];
}
```

- [ ] **Step 7: Build**

Run: `dotnet build Overflow.StatsService`
Expected: `Build succeeded.` with `0 Error(s)`.

- [ ] **Step 8: Commit**

```bash
git add Overflow.StatsService/Models Overflow.StatsService/Features/Chat/LatencyHistogram.cs
git commit -m "feat(stats): add chat statistics documents"
```

---

### Task 3: Histogram bucketing and percentiles (Model: Sonnet)

**Files:**
- Modify: `Overflow.StatsService/Features/Chat/LatencyHistogram.cs`
- Test: `tests/Overflow.StatsService.Tests/Unit/LatencyHistogramTests.cs`
- Delete: `tests/Overflow.StatsService.Tests/Unit/SmokeTests.cs`

- [ ] **Step 1: Write the failing tests** `Unit/LatencyHistogramTests.cs`

```csharp
using Overflow.StatsService.Features.Chat;

namespace Overflow.StatsService.Tests.Unit;

public class LatencyHistogramTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(250, 0)]
    [InlineData(251, 1)]
    [InlineData(1_000, 2)]
    [InlineData(1_200, 3)]
    [InlineData(300_000, 10)]
    [InlineData(300_001, 11)]
    public void BucketFor_UsesInclusiveUpperBounds(int ms, int expected) =>
        Assert.Equal(expected, LatencyHistogram.BucketFor(ms));

    [Fact]
    public void Empty_HasOneBucketMoreThanBounds() =>
        Assert.Equal(LatencyHistogram.UpperBoundsMs.Length + 1, LatencyHistogram.Empty().Length);

    [Fact]
    public void Percentile_OfEmptyHistogram_IsNull() =>
        Assert.Null(LatencyHistogram.Percentile(LatencyHistogram.Empty(), 0.5));

    [Fact]
    public void Percentile_InterpolatesInsideSingleBucket()
    {
        var counts = LatencyHistogram.Empty();
        counts[2] = 10; // (500, 1000]

        Assert.Equal(750d, LatencyHistogram.Percentile(counts, 0.5));   // target rank 5 of 10
        Assert.Equal(1_000d, LatencyHistogram.Percentile(counts, 0.95)); // target rank 10 of 10
    }

    [Fact]
    public void Percentile_AcrossTwoBuckets()
    {
        var counts = LatencyHistogram.Empty();
        counts[0] = 50; // (0, 250]
        counts[3] = 50; // (1000, 2000]

        Assert.Equal(250d, LatencyHistogram.Percentile(counts, 0.5));
        Assert.Equal(1_900d, LatencyHistogram.Percentile(counts, 0.95)); // rank 95: 45th of 50 in bucket 3
    }

    [Fact]
    public void Percentile_InOverflowBucket_ReturnsItsLowerBound()
    {
        var counts = LatencyHistogram.Empty();
        counts[^1] = 5;

        Assert.Equal(300_000d, LatencyHistogram.Percentile(counts, 0.5));
    }

    [Fact]
    public void Merge_SumsBucketwise_AndToleratesShorterArrays()
    {
        var a = LatencyHistogram.Empty();
        a[1] = 2;
        var b = new[] { 1, 3 };

        var merged = LatencyHistogram.Merge([a, b]);

        Assert.Equal(LatencyHistogram.BucketCount, merged.Length);
        Assert.Equal(1, merged[0]);
        Assert.Equal(5, merged[1]);
    }
}
```

- [ ] **Step 2: Run to verify RED**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~LatencyHistogramTests"`
Expected: build FAIL — `'LatencyHistogram' does not contain a definition for 'BucketFor'` (also `Percentile`, `Merge`).

- [ ] **Step 3: Implement** — replace the body of `LatencyHistogram.cs` with:

```csharp
namespace Overflow.StatsService.Features.Chat;

public static class LatencyHistogram
{
    /// <summary>Inclusive upper bounds in ms; bucket <c>i</c> holds values in <c>(bounds[i-1], bounds[i]]</c>; the last bucket is unbounded.</summary>
    public static readonly int[] UpperBoundsMs = [250, 500, 1_000, 2_000, 4_000, 8_000, 15_000, 30_000, 60_000, 120_000, 300_000];

    public static int BucketCount => UpperBoundsMs.Length + 1;

    public static int[] Empty() => new int[BucketCount];

    public static int BucketFor(int ms)
    {
        for (var i = 0; i < UpperBoundsMs.Length; i++)
        {
            if (ms <= UpperBoundsMs[i])
            {
                return i;
            }
        }

        return UpperBoundsMs.Length;
    }

    /// <summary>Bucket-wise sum. Shorter arrays are treated as zero-padded.</summary>
    public static int[] Merge(IEnumerable<int[]> histograms)
    {
        var result = Empty();
        foreach (var h in histograms)
        {
            for (var i = 0; i < Math.Min(h.Length, result.Length); i++)
            {
                result[i] += h[i];
            }
        }

        return result;
    }

    /// <summary>
    /// Approximate percentile (p in 0..1): finds the bucket containing the nearest-rank target and interpolates
    /// linearly inside it. The unbounded last bucket returns its lower bound. Null when there are no samples.
    /// </summary>
    public static double? Percentile(IReadOnlyList<int> counts, double p)
    {
        long total = 0;
        foreach (var c in counts)
        {
            total += c;
        }

        if (total == 0)
        {
            return null;
        }

        var target = Math.Max(1L, (long)Math.Ceiling(p * total));
        long cumulative = 0;
        for (var i = 0; i < counts.Count; i++)
        {
            if (counts[i] <= 0 || cumulative + counts[i] < target)
            {
                cumulative += Math.Max(0, counts[i]);
                continue;
            }

            var lower = i == 0 ? 0 : UpperBoundsMs[i - 1];
            if (i >= UpperBoundsMs.Length)
            {
                return lower;
            }

            var fraction = (double)(target - cumulative) / counts[i];
            return lower + fraction * (UpperBoundsMs[i] - lower);
        }

        return UpperBoundsMs[^1];
    }
}
```

- [ ] **Step 4: Delete the smoke test**

Run: `git rm -f tests/Overflow.StatsService.Tests/Unit/SmokeTests.cs`

- [ ] **Step 5: Run to verify GREEN**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~LatencyHistogramTests"`
Expected: `Passed!  - Failed: 0, Passed: 13, Skipped: 0` (7 theory rows + 6 facts).

- [ ] **Step 6: Commit**

```bash
git add Overflow.StatsService/Features/Chat/LatencyHistogram.cs tests/Overflow.StatsService.Tests
git commit -m "feat(stats): add latency histogram buckets and percentile estimation"
```

---

### Task 4: Pure event → document logic (Model: Sonnet)

**Files:**
- Create: `Overflow.StatsService/Features/Chat/ChatStatsApplier.cs`
- Test: `tests/Overflow.StatsService.Tests/Unit/ChatStatsApplierTests.cs`

- [ ] **Step 1: Write the failing tests**

```csharp
using Overflow.Contracts;
using Overflow.StatsService.Features.Chat;
using Overflow.StatsService.Models;
using Overflow.StatsService.Tests.Infrastructure;

namespace Overflow.StatsService.Tests.Unit;

public class ChatStatsApplierTests
{
    private static UserDailyChatStats NewUser() =>
        new() { Id = "u1:2031-01-05", UserId = "u1", Date = new DateOnly(2031, 1, 5) };

    private static ModelDailyStats NewModel() =>
        new() { Id = "m1:2031-01-05", ModelId = "m1", Date = new DateOnly(2031, 1, 5) };

    private static GlobalDailyStats NewGlobal() =>
        new() { Id = "2031-01-05", Date = new DateOnly(2031, 1, 5) };

    [Fact]
    public void User_Completed_CountsMessageTokensAndModel()
    {
        var doc = NewUser();

        ChatStatsApplier.Apply(doc, TestEvents.Completed(prompt: 10, completion: 20));
        ChatStatsApplier.Apply(doc, TestEvents.Completed(status: ChatMessageStatus.Stopped, prompt: 5, completion: 1));

        Assert.Equal(2, doc.Messages);
        Assert.Equal(15, doc.PromptTokens);
        Assert.Equal(21, doc.CompletionTokens);
        Assert.Equal(2, doc.ByModel["m1"]);
    }

    [Fact]
    public void User_Failed_CountsTokensButNotMessageOrModel()
    {
        var doc = NewUser();

        ChatStatsApplier.Apply(doc, TestEvents.Completed(status: ChatMessageStatus.Failed, prompt: 7, completion: 0));

        Assert.Equal(0, doc.Messages);
        Assert.Equal(7, doc.PromptTokens);
        Assert.Empty(doc.ByModel);
    }

    [Fact]
    public void User_TopicCreated_IncrementsTopics()
    {
        var doc = NewUser();

        ChatStatsApplier.Apply(doc, TestEvents.TopicCreated());

        Assert.Equal(1, doc.TopicsCreated);
    }

    [Fact]
    public void Model_Completed_RecordsStatusTokensAndHistograms()
    {
        var doc = NewModel();

        ChatStatsApplier.Apply(doc, TestEvents.Completed(prompt: 10, completion: 20, latencyMs: 1_200, ttftMs: 300));

        Assert.Equal(1, doc.Completed);
        Assert.Equal(10, doc.PromptTokens);
        Assert.Equal(20, doc.CompletionTokens);
        Assert.Equal(1_200, doc.LatencySumMs);
        Assert.Equal(1, doc.LatencyCount);
        Assert.Equal(1, doc.LatencyBuckets[3]); // (1000, 2000]
        Assert.Equal(300, doc.TtftSumMs);
        Assert.Equal(1, doc.TtftCount);
        Assert.Equal(1, doc.TtftBuckets[1]); // (250, 500]
    }

    [Fact]
    public void Model_Completed_WithoutTtft_SkipsTtftHistogram()
    {
        var doc = NewModel();

        ChatStatsApplier.Apply(doc, TestEvents.Completed(ttftMs: null));

        Assert.Equal(0, doc.TtftCount);
        Assert.Equal(0, doc.TtftBuckets.Sum());
        Assert.Equal(1, doc.LatencyCount);
    }

    [Theory]
    [InlineData(ChatMessageStatus.Stopped)]
    [InlineData(ChatMessageStatus.Failed)]
    public void Model_NonCompleted_CountsStatusOnly_NoLatency(ChatMessageStatus status)
    {
        var doc = NewModel();

        ChatStatsApplier.Apply(doc, TestEvents.Completed(status: status));

        Assert.Equal(status == ChatMessageStatus.Stopped ? 1 : 0, doc.Stopped);
        Assert.Equal(status == ChatMessageStatus.Failed ? 1 : 0, doc.Failed);
        Assert.Equal(0, doc.LatencyCount);
        Assert.Equal(0, doc.LatencyBuckets.Sum());
    }

    [Theory]
    [InlineData(null, ChatRating.Up, 1, 0)]
    [InlineData(null, ChatRating.Down, 0, 1)]
    [InlineData(ChatRating.Up, ChatRating.Down, -1, 1)]   // switch: -previous / +current
    [InlineData(ChatRating.Down, ChatRating.Up, 1, -1)]
    [InlineData(ChatRating.Up, null, -1, 0)]              // un-rate on a later day goes negative
    [InlineData(ChatRating.Down, null, 0, -1)]
    [InlineData(ChatRating.Up, ChatRating.Up, 0, 0)]
    public void Model_Rated_AppliesMinusPreviousPlusCurrent(ChatRating? previous, ChatRating? current, int up, int down)
    {
        var doc = NewModel();

        ChatStatsApplier.Apply(doc, TestEvents.Rated(previous, current));

        Assert.Equal(up, doc.Up);
        Assert.Equal(down, doc.Down);
    }

    [Fact]
    public void Global_CountsNonFailedMessagesTokensAndTopics()
    {
        var doc = NewGlobal();

        ChatStatsApplier.Apply(doc, TestEvents.Completed(prompt: 10, completion: 20));
        ChatStatsApplier.Apply(doc, TestEvents.Completed(status: ChatMessageStatus.Failed, prompt: 3, completion: 0));
        ChatStatsApplier.Apply(doc, TestEvents.TopicCreated());

        Assert.Equal(1, doc.Messages);
        Assert.Equal(13, doc.PromptTokens);
        Assert.Equal(20, doc.CompletionTokens);
        Assert.Equal(1, doc.TopicsCreated);
    }
}
```

- [ ] **Step 2: Run to verify RED**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~ChatStatsApplierTests"`
Expected: build FAIL — `The name 'ChatStatsApplier' does not exist in the current context`.

- [ ] **Step 3: Implement** `Features/Chat/ChatStatsApplier.cs`

```csharp
using Overflow.Contracts;
using Overflow.StatsService.Models;

namespace Overflow.StatsService.Features.Chat;

/// <summary>Pure event → document mutations. The Marten projection only loads/creates docs and calls these.</summary>
public static class ChatStatsApplier
{
    private static bool IsVisibleReply(ChatMessageStatus status) => status != ChatMessageStatus.Failed;

    public static void Apply(UserDailyChatStats doc, ChatMessageCompleted e)
    {
        doc.PromptTokens += e.PromptTokens;
        doc.CompletionTokens += e.CompletionTokens;
        if (!IsVisibleReply(e.Status))
        {
            return;
        }

        doc.Messages++;
        var model = ChatStatsIds.ModelKey(e.ModelId);
        doc.ByModel[model] = doc.ByModel.GetValueOrDefault(model) + 1;
    }

    public static void Apply(UserDailyChatStats doc, ChatTopicCreated e) => doc.TopicsCreated++;

    public static void Apply(ModelDailyStats doc, ChatMessageCompleted e)
    {
        doc.PromptTokens += e.PromptTokens;
        doc.CompletionTokens += e.CompletionTokens;

        switch (e.Status)
        {
            case ChatMessageStatus.Completed:
                doc.Completed++;
                doc.LatencySumMs += e.LatencyMs;
                doc.LatencyCount++;
                doc.LatencyBuckets[LatencyHistogram.BucketFor(e.LatencyMs)]++;
                if (e.TtftMs is { } ttft)
                {
                    doc.TtftSumMs += ttft;
                    doc.TtftCount++;
                    doc.TtftBuckets[LatencyHistogram.BucketFor(ttft)]++;
                }

                break;
            case ChatMessageStatus.Stopped:
                doc.Stopped++;
                break;
            case ChatMessageStatus.Failed:
                doc.Failed++;
                break;
        }
    }

    /// <summary>Rating changes apply −previous / +current on the day of the rating.</summary>
    public static void Apply(ModelDailyStats doc, ChatMessageRated e)
    {
        doc.Up += Delta(e.Current, ChatRating.Up) - Delta(e.Previous, ChatRating.Up);
        doc.Down += Delta(e.Current, ChatRating.Down) - Delta(e.Previous, ChatRating.Down);
    }

    public static void Apply(GlobalDailyStats doc, ChatMessageCompleted e)
    {
        doc.PromptTokens += e.PromptTokens;
        doc.CompletionTokens += e.CompletionTokens;
        if (IsVisibleReply(e.Status))
        {
            doc.Messages++;
        }
    }

    public static void Apply(GlobalDailyStats doc, ChatTopicCreated e) => doc.TopicsCreated++;

    private static int Delta(ChatRating? value, ChatRating target) => value == target ? 1 : 0;
}
```

- [ ] **Step 4: Run to verify GREEN**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~ChatStatsApplierTests"`
Expected: `Passed!  - Failed: 0, Passed: 15, Skipped: 0`

- [ ] **Step 5: Commit**

```bash
git add Overflow.StatsService/Features/Chat/ChatStatsApplier.cs tests/Overflow.StatsService.Tests/Unit/ChatStatsApplierTests.cs
git commit -m "feat(stats): add pure chat event to document logic"
```

---

### Task 5: Marten config, inline projection, test fixture (Model: Sonnet)

**Files:**
- Create: `Overflow.StatsService/Extensions/ChatStatsMartenExtensions.cs`
- Create: `Overflow.StatsService/Projections/ChatStatsProjection.cs`
- Create: `tests/Overflow.StatsService.Tests/Infrastructure/MartenFixture.cs`
- Test: `tests/Overflow.StatsService.Tests/Integration/ChatStatsProjectionTests.cs`
- Modify: `Overflow.StatsService/Program.cs` (event types + projection registration)

> Marten note: an inline projection's `LoadAsync` reads committed rows, so **append one event per session and `SaveChangesAsync` after each** (the intake handlers do exactly this). Marten discovers `Project(IEvent<T>, IDocumentOperations, CancellationToken)` by convention; the class is `partial` like the existing projections.

- [ ] **Step 1: `Extensions/ChatStatsMartenExtensions.cs`**

```csharp
using JasperFx.Events;
using JasperFx.Events.Projections;
using Marten;
using Overflow.Contracts;
using Overflow.StatsService.Models;
using Overflow.StatsService.Projections;

namespace Overflow.StatsService.Extensions;

public static class ChatStatsMartenExtensions
{
    /// <summary>Chat statistics: event types, document indexes and the inline projection. Shared by Program and tests.</summary>
    public static StoreOptions ConfigureChatStats(this StoreOptions opts)
    {
        opts.Events.StreamIdentity = StreamIdentity.AsString;
        opts.Events.AddEventType<ChatMessageCompleted>();
        opts.Events.AddEventType<ChatTopicCreated>();
        opts.Events.AddEventType<ChatTopicDeleted>();
        opts.Events.AddEventType<ChatMessageRated>();

        opts.Schema.For<UserDailyChatStats>().Index(x => x.UserId).Index(x => x.Date);
        opts.Schema.For<ModelDailyStats>().Index(x => x.Date);
        opts.Schema.For<DailyActiveUser>().Index(x => x.UserId).Index(x => x.Date);
        opts.Schema.For<GlobalDailyStats>().Index(x => x.Date);

        opts.Projections.Add(new ChatStatsProjection(), ProjectionLifecycle.Inline);
        return opts;
    }
}
```

- [ ] **Step 2: Write `Infrastructure/MartenFixture.cs`**

```csharp
using Marten;
using Overflow.StatsService.Extensions;
using Testcontainers.PostgreSql;

namespace Overflow.StatsService.Tests.Infrastructure;

public sealed class MartenFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;

    public string ConnectionString =>
        _container?.GetConnectionString() ?? throw new InvalidOperationException("Docker unavailable");

    public IDocumentStore Store { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await _container.StartAsync();

        Store = DocumentStore.For(opts =>
        {
            opts.Connection(ConnectionString);
            opts.ConfigureChatStats();
        });
    }

    public async Task DisposeAsync()
    {
        Store?.Dispose();
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class MartenCollection : ICollectionFixture<MartenFixture>
{
    public const string Name = "marten";
}
```

- [ ] **Step 3: Write the failing integration tests** `Integration/ChatStatsProjectionTests.cs`

```csharp
using Overflow.Contracts;
using Overflow.StatsService.Models;
using Overflow.StatsService.Tests.Infrastructure;

namespace Overflow.StatsService.Tests.Integration;

[Collection(MartenCollection.Name)]
public class ChatStatsProjectionTests(MartenFixture fx)
{
    private async Task Append(string stream, object evt)
    {
        await using var s = fx.Store.LightweightSession();
        s.Events.Append(stream, evt);
        await s.SaveChangesAsync();
    }

    [DockerFact]
    public async Task Completed_UpdatesUserModelGlobalAndDau()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        var day = new DateOnly(2031, 3, 1);

        await Append(user, TestEvents.Completed(user, model, prompt: 10, completion: 20, latencyMs: 1_200, at: at));
        await Append(user, TestEvents.Completed(user, model, prompt: 1, completion: 2, latencyMs: 100, at: at));

        await using var q = fx.Store.QuerySession();
        var u = await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, day));
        var m = await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily(model, day));
        var g = await q.LoadAsync<GlobalDailyStats>(ChatStatsIds.GlobalDaily(day));
        var dau = await q.LoadAsync<DailyActiveUser>(ChatStatsIds.ActiveUser(user, day));

        Assert.NotNull(u);
        Assert.Equal(2, u.Messages);
        Assert.Equal(11, u.PromptTokens);
        Assert.Equal(2, u.ByModel[model]);
        Assert.NotNull(m);
        Assert.Equal(2, m.Completed);
        Assert.Equal(2, m.LatencyBuckets.Sum());
        Assert.NotNull(g);
        Assert.Equal(2, g.Messages);
        Assert.NotNull(dau);
        Assert.Equal(user, dau.UserId);
    }

    [DockerFact]
    public async Task TopicCreated_UpdatesUserAndGlobal()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 3, 2, 8, 0, 0, DateTimeKind.Utc);
        var day = new DateOnly(2031, 3, 2);

        await Append(user, TestEvents.TopicCreated(user, at: at));

        await using var q = fx.Store.QuerySession();
        Assert.Equal(1, (await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, day)))!.TopicsCreated);
        Assert.Equal(1, (await q.LoadAsync<GlobalDailyStats>(ChatStatsIds.GlobalDaily(day)))!.TopicsCreated);
    }

    [DockerFact]
    public async Task Rated_AppliesMinusPreviousPlusCurrent_OnRatingDay()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 3, 3, 8, 0, 0, DateTimeKind.Utc);
        var day = new DateOnly(2031, 3, 3);

        await Append(user, TestEvents.Rated(null, ChatRating.Up, user, model, at));
        await Append(user, TestEvents.Rated(ChatRating.Up, ChatRating.Down, user, model, at));

        await using var q = fx.Store.QuerySession();
        var m = await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily(model, day));
        Assert.NotNull(m);
        Assert.Equal(0, m.Up);
        Assert.Equal(1, m.Down);
    }

    [DockerFact]
    public async Task Rated_WithEmptyModelId_IsStoredAsUnknown()
    {
        var at = new DateTime(2031, 3, 4, 8, 0, 0, DateTimeKind.Utc);

        await Append($"u-{Guid.NewGuid():N}", TestEvents.Rated(null, ChatRating.Up, model: "", at: at));

        await using var q = fx.Store.QuerySession();
        var m = await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily("unknown", new DateOnly(2031, 3, 4)));
        Assert.NotNull(m);
        Assert.Equal("unknown", m.ModelId);
        Assert.Equal(1, m.Up);
    }
}
```

- [ ] **Step 4: Run to verify RED**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~ChatStatsProjectionTests"`
Expected: build FAIL — `The type or namespace name 'ChatStatsProjection' could not be found` (it is referenced by `ConfigureChatStats`). With Docker available, after creating an empty projection the tests would fail on `Assert.NotNull`.

- [ ] **Step 5: Implement** `Projections/ChatStatsProjection.cs`

```csharp
using JasperFx.Events;
using Marten;
using Marten.Events.Projections;
using Overflow.Contracts;
using Overflow.StatsService.Features.Chat;
using Overflow.StatsService.Models;

namespace Overflow.StatsService.Projections;

public partial class ChatStatsProjection : EventProjection
{
    // Marten discovers Project(IEvent<T>, IDocumentOperations, CancellationToken) by convention.
    public async Task Project(IEvent<ChatMessageCompleted> ev, IDocumentOperations ops, CancellationToken ct)
    {
        var e = ev.Data;
        var day = ChatStatsIds.DayOf(e.Completed);
        var modelKey = ChatStatsIds.ModelKey(e.ModelId);

        var user = await LoadOr(ops, ChatStatsIds.UserDaily(e.UserId, day), ct,
            id => new UserDailyChatStats { Id = id, UserId = e.UserId, Date = day });
        ChatStatsApplier.Apply(user, e);
        ops.Store(user);

        var model = await LoadOr(ops, ChatStatsIds.ModelDaily(modelKey, day), ct,
            id => new ModelDailyStats { Id = id, ModelId = modelKey, Date = day });
        ChatStatsApplier.Apply(model, e);
        ops.Store(model);

        var global = await LoadOr(ops, ChatStatsIds.GlobalDaily(day), ct,
            id => new GlobalDailyStats { Id = id, Date = day });
        ChatStatsApplier.Apply(global, e);
        ops.Store(global);

        // Blind upsert: the marker carries no counters.
        ops.Store(new DailyActiveUser { Id = ChatStatsIds.ActiveUser(e.UserId, day), UserId = e.UserId, Date = day });
    }

    public async Task Project(IEvent<ChatTopicCreated> ev, IDocumentOperations ops, CancellationToken ct)
    {
        var e = ev.Data;
        var day = ChatStatsIds.DayOf(e.Created);

        var user = await LoadOr(ops, ChatStatsIds.UserDaily(e.UserId, day), ct,
            id => new UserDailyChatStats { Id = id, UserId = e.UserId, Date = day });
        ChatStatsApplier.Apply(user, e);
        ops.Store(user);

        var global = await LoadOr(ops, ChatStatsIds.GlobalDaily(day), ct,
            id => new GlobalDailyStats { Id = id, Date = day });
        ChatStatsApplier.Apply(global, e);
        ops.Store(global);
    }

    public async Task Project(IEvent<ChatMessageRated> ev, IDocumentOperations ops, CancellationToken ct)
    {
        var e = ev.Data;
        var day = ChatStatsIds.DayOf(e.Rated);
        var modelKey = ChatStatsIds.ModelKey(e.ModelId);

        var model = await LoadOr(ops, ChatStatsIds.ModelDaily(modelKey, day), ct,
            id => new ModelDailyStats { Id = id, ModelId = modelKey, Date = day });
        ChatStatsApplier.Apply(model, e);
        ops.Store(model);
    }

    private static async Task<T> LoadOr<T>(IDocumentOperations ops, string id, CancellationToken ct, Func<string, T> create)
        where T : notnull =>
        await ops.LoadAsync<T>(id, ct) ?? create(id);
}
```

- [ ] **Step 6: Wire into `Program.cs`** — inside the `AddMarten(opts => { ... })` lambda, after the existing `opts.Projections.Add(new TopUsersProjection(), ...)` line add:

```csharp
    opts.ConfigureChatStats();
```
and add `using Overflow.StatsService.Extensions;` is already present (`PostgresDbExtensions` lives in that namespace) — no new using needed.

- [ ] **Step 7: Run to verify GREEN**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~ChatStatsProjectionTests"`
Expected (Docker available): `Passed!  - Failed: 0, Passed: 4, Skipped: 0`. Without Docker: `Skipped: 4` — **flag this explicitly in the report**.

- [ ] **Step 8: Build the service**

Run: `dotnet build Overflow.StatsService`
Expected: `Build succeeded.`

- [ ] **Step 9: Commit**

```bash
git add Overflow.StatsService tests/Overflow.StatsService.Tests
git commit -m "feat(stats): add chat stats Marten projection and integration fixture"
```

---

### Task 6: Write gate and event intake handlers (Model: Sonnet)

**Files:**
- Create: `Overflow.StatsService/Infrastructure/StatsWriteGate.cs`
- Create: `Overflow.StatsService/MessageHandlers/ChatEventsHandler.cs`
- Modify: `Overflow.StatsService/Program.cs` (register gate)
- Test: `tests/Overflow.StatsService.Tests/Integration/StatsWriteGateTests.cs`
- Test: `tests/Overflow.StatsService.Tests/Integration/ChatEventsHandlerTests.cs`

- [ ] **Step 1: Write the failing gate test** `Integration/StatsWriteGateTests.cs`

```csharp
using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.Tests.Infrastructure;

namespace Overflow.StatsService.Tests.Integration;

[Collection(MartenCollection.Name)]
public class StatsWriteGateTests(MartenFixture fx)
{
    [DockerFact]
    public async Task SecondAcquire_WaitsUntilFirstIsReleased()
    {
        var gate = new StatsWriteGate(fx.ConnectionString);

        var first = await gate.AcquireAsync(CancellationToken.None);
        var secondTask = gate.AcquireAsync(CancellationToken.None);

        await Task.Delay(500);
        Assert.False(secondTask.IsCompleted);

        await first.DisposeAsync();
        var second = await secondTask.WaitAsync(TimeSpan.FromSeconds(10));
        await second.DisposeAsync();
    }
}
```

- [ ] **Step 2: Write the failing handler tests** `Integration/ChatEventsHandlerTests.cs`

```csharp
using Overflow.Contracts;
using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.MessageHandlers;
using Overflow.StatsService.Models;
using Overflow.StatsService.Tests.Infrastructure;

namespace Overflow.StatsService.Tests.Integration;

[Collection(MartenCollection.Name)]
public class ChatEventsHandlerTests(MartenFixture fx)
{
    private StatsWriteGate Gate => new(fx.ConnectionString);

    [DockerFact]
    public async Task Completed_AppendsToUserStream_AndProjects()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 4, 1, 9, 0, 0, DateTimeKind.Utc);

        await using (var s = fx.Store.LightweightSession())
        {
            await ChatEventsHandler.Handle(TestEvents.Completed(user, model, at: at), s, Gate, default);
        }

        await using var q = fx.Store.QuerySession();
        var events = await q.Events.FetchStreamAsync(user);
        Assert.Single(events);
        Assert.IsType<ChatMessageCompleted>(events[0].Data);
        Assert.Equal(1, (await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, new DateOnly(2031, 4, 1))))!.Messages);
    }

    [DockerFact]
    public async Task AllFourEventTypes_AreAppendedToTheSameStream()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 4, 2, 9, 0, 0, DateTimeKind.Utc);

        await using (var s = fx.Store.LightweightSession())
        {
            await ChatEventsHandler.Handle(TestEvents.TopicCreated(user, at: at), s, Gate, default);
        }
        await using (var s = fx.Store.LightweightSession())
        {
            await ChatEventsHandler.Handle(TestEvents.Completed(user, at: at), s, Gate, default);
        }
        await using (var s = fx.Store.LightweightSession())
        {
            await ChatEventsHandler.Handle(TestEvents.Rated(null, ChatRating.Up, user, at: at), s, Gate, default);
        }
        await using (var s = fx.Store.LightweightSession())
        {
            await ChatEventsHandler.Handle(TestEvents.TopicDeleted(user, at), s, Gate, default);
        }

        await using var q = fx.Store.QuerySession();
        var events = await q.Events.FetchStreamAsync(user);
        Assert.Equal(4, events.Count);
    }

    [DockerFact]
    public async Task ConcurrentCompletedEvents_ForTheSameKeys_DoNotLoseUpdates()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 4, 3, 9, 0, 0, DateTimeKind.Utc);
        var day = new DateOnly(2031, 4, 3);
        var gate = Gate;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var s = fx.Store.LightweightSession();
            await ChatEventsHandler.Handle(TestEvents.Completed(user, model, at: at), s, gate, default);
        }));

        await using var q = fx.Store.QuerySession();
        var u = await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, day));
        var m = await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily(model, day));
        Assert.Equal(20, u!.Messages);
        Assert.Equal(20, m!.Completed);
        Assert.Equal(20, m.LatencyBuckets.Sum());
    }
}
```

- [ ] **Step 3: Run to verify RED**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~StatsWriteGateTests|FullyQualifiedName~ChatEventsHandlerTests"`
Expected: build FAIL — `The type or namespace name 'StatsWriteGate' could not be found`, `'ChatEventsHandler' ...`.

- [ ] **Step 4: Implement the gate** `Infrastructure/StatsWriteGate.cs`

```csharp
using Npgsql;

namespace Overflow.StatsService.Infrastructure;

/// <summary>
/// Serialises read-modify-write statistics intake across all pods using a Postgres session-level advisory lock held
/// on a dedicated connection. Inline projections load a document, mutate it and store it back; without this gate,
/// two concurrent handlers touching the same day/model document would lose one update.
/// Trade-off: intake is single-writer, which is fine for chat volume (a few events per second at most).
/// </summary>
public sealed class StatsWriteGate(string connectionString)
{
    private const long LockKey = 7_302_001;

    public async Task<IAsyncDisposable> AcquireAsync(CancellationToken ct)
    {
        var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("select pg_advisory_lock(@key)", connection);
            cmd.Parameters.AddWithValue("key", LockKey);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        return new Releaser(connection);
    }

    private sealed class Releaser(NpgsqlConnection connection) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var cmd = new NpgsqlCommand("select pg_advisory_unlock(@key)", connection);
                cmd.Parameters.AddWithValue("key", LockKey);
                await cmd.ExecuteNonQueryAsync(CancellationToken.None);
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }
}
```

- [ ] **Step 5: Implement the handlers** `MessageHandlers/ChatEventsHandler.cs`

```csharp
using Marten;
using Overflow.Contracts;
using Overflow.StatsService.Infrastructure;

namespace Overflow.StatsService.MessageHandlers;

/// <summary>
/// Appends chat events to the user's Marten stream (stream id = userId). The inline <c>ChatStatsProjection</c>
/// updates the daily documents in the same transaction; <see cref="StatsWriteGate"/> prevents lost updates.
/// </summary>
public class ChatEventsHandler
{
    public static Task Handle(ChatMessageCompleted message, IDocumentSession session, StatsWriteGate gate, CancellationToken ct) =>
        AppendAsync(message.UserId, message, session, gate, ct);

    public static Task Handle(ChatTopicCreated message, IDocumentSession session, StatsWriteGate gate, CancellationToken ct) =>
        AppendAsync(message.UserId, message, session, gate, ct);

    public static Task Handle(ChatTopicDeleted message, IDocumentSession session, StatsWriteGate gate, CancellationToken ct) =>
        AppendAsync(message.UserId, message, session, gate, ct);

    public static Task Handle(ChatMessageRated message, IDocumentSession session, StatsWriteGate gate, CancellationToken ct) =>
        AppendAsync(message.UserId, message, session, gate, ct);

    private static async Task AppendAsync(string userId, object message, IDocumentSession session, StatsWriteGate gate,
        CancellationToken ct)
    {
        await using var _ = await gate.AcquireAsync(ct);
        session.Events.Append(userId, message);
        await session.SaveChangesAsync(ct);
    }
}
```

- [ ] **Step 6: Register the gate in `Program.cs`** — directly after `await connString.EnsurePostgresDatabaseExistsAsync();` add:

```csharp
builder.Services.AddSingleton(new Overflow.StatsService.Infrastructure.StatsWriteGate(connString));
```

- [ ] **Step 7: Run to verify GREEN**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~StatsWriteGateTests|FullyQualifiedName~ChatEventsHandlerTests"`
Expected (Docker): `Passed!  - Failed: 0, Passed: 4, Skipped: 0`. If the concurrency test fails with a count below 20, the gate is not held across `SaveChangesAsync` — do not weaken the assertion.

- [ ] **Step 8: Commit**

```bash
git add Overflow.StatsService tests/Overflow.StatsService.Tests
git commit -m "feat(stats): consume chat events with cross-pod write gate"
```

---

### Task 7: User deletion cleanup (Model: Sonnet)

**Files:**
- Modify: `Overflow.StatsService/MessageHandlers/UserDeletedHandler.cs`
- Test: `tests/Overflow.StatsService.Tests/Integration/UserDeletedHandlerTests.cs`

- [ ] **Step 1: Write the failing test**

```csharp
using Microsoft.Extensions.Diagnostics.Testing;
using Overflow.Contracts;
using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.MessageHandlers;
using Overflow.StatsService.Models;
using Overflow.StatsService.Tests.Infrastructure;
using ZiggyCreatures.Caching.Fusion;

namespace Overflow.StatsService.Tests.Integration;

[Collection(MartenCollection.Name)]
public class UserDeletedHandlerTests(MartenFixture fx)
{
    [DockerFact]
    public async Task DeletesUserDocsAndArchivesStream_KeepsOthersAndAggregates()
    {
        var gate = new StatsWriteGate(fx.ConnectionString);
        var victim = $"u-{Guid.NewGuid():N}";
        var other = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 5, 1, 9, 0, 0, DateTimeKind.Utc);
        var day = new DateOnly(2031, 5, 1);

        foreach (var user in new[] { victim, other })
        {
            await using var s = fx.Store.LightweightSession();
            await ChatEventsHandler.Handle(TestEvents.Completed(user, model, at: at), s, gate, default);
        }

        var logger = new FakeLogger<UserDeletedHandler>();
        using var cache = new FusionCache(new FusionCacheOptions());
        await using (var s = fx.Store.LightweightSession())
        {
            await UserDeletedHandler.Handle(new UserDeleted(victim), s, cache, logger, default);
        }

        await using var q = fx.Store.QuerySession();
        Assert.Null(await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(victim, day)));
        Assert.Null(await q.LoadAsync<DailyActiveUser>(ChatStatsIds.ActiveUser(victim, day)));
        Assert.Empty(await q.Events.FetchStreamAsync(victim));

        Assert.NotNull(await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(other, day)));
        Assert.Single(await q.Events.FetchStreamAsync(other));
        Assert.Equal(2, (await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily(model, day)))!.Completed); // aggregates kept
        Assert.Contains(victim, logger.Collector.LatestRecord.Message);
    }
}
```

- [ ] **Step 2: Run to verify RED**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~UserDeletedHandlerTests"`
Expected: build FAIL — `No overload for method 'Handle' takes 5 arguments`.

- [ ] **Step 3: Replace `UserDeletedHandler.cs`**

```csharp
using Marten;
using Overflow.Common;
using Overflow.Contracts;
using Overflow.StatsService.Models;
using ZiggyCreatures.Caching.Fusion;

namespace Overflow.StatsService.MessageHandlers;

public class UserDeletedHandler
{
    public static async Task Handle(UserDeleted message, IDocumentSession session, IFusionCache cache,
        ILogger<UserDeletedHandler> logger, CancellationToken ct)
    {
        // Personal chat statistics: per-user daily docs + DAU markers, and the user's event stream.
        // ModelDailyStats / GlobalDailyStats hold no personal data and are kept.
        session.DeleteWhere<UserDailyChatStats>(x => x.UserId == message.UserId);
        session.DeleteWhere<DailyActiveUser>(x => x.UserId == message.UserId);
        session.Events.ArchiveStream(message.UserId);
        await session.SaveChangesAsync(ct);

        // Q&A-era cache (removed in Phase 4).
        await cache.RemoveByTagAsync(CacheTags.TopUsers, token: ct);

        logger.LogInformation("UserDeleted cleanup: removed chat statistics and archived stream for {UserId}", message.UserId);
    }
}
```

- [ ] **Step 4: Run to verify GREEN**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~UserDeletedHandlerTests"`
Expected (Docker): `Passed!  - Failed: 0, Passed: 1, Skipped: 0`.

- [ ] **Step 5: Commit**

```bash
git add Overflow.StatsService/MessageHandlers/UserDeletedHandler.cs tests/Overflow.StatsService.Tests/Integration/UserDeletedHandlerTests.cs
git commit -m "feat(stats): delete personal chat statistics on user deletion"
```

---

### Task 8: Response DTOs and pure aggregation (Model: Sonnet)

**Files:**
- Create: `Overflow.StatsService/Features/Chat/ChatStatsDtos.cs`
- Create: `Overflow.StatsService/Features/Chat/ChatStatsAggregator.cs`
- Test: `tests/Overflow.StatsService.Tests/Unit/ChatStatsAggregatorTests.cs`
- Test: `tests/Overflow.StatsService.Tests/Unit/DaysWindowTests.cs`

- [ ] **Step 1: `ChatStatsDtos.cs`**

```csharp
namespace Overflow.StatsService.Features.Chat;

public record UserTotals(int Topics, int Messages, long PromptTokens, long CompletionTokens, int ActiveDays);

public record DailyCount(DateOnly Date, int Messages);

/// <summary><c>Daily</c> contains only days with at least one message (heatmap input).</summary>
public record MyChatStats(int Days, UserTotals Totals, string? FavouriteModel, IReadOnlyList<DailyCount> Daily);

public record ModelShare(string ModelId, int Messages);

public record PublicChatStats(int Days, int Chats, int Messages, IReadOnlyList<ModelShare> TopModels);

public record OverviewDay(DateOnly Date, int ActiveUsers, int Messages, int TopicsCreated, long PromptTokens, long CompletionTokens);

/// <summary><c>Daily</c> is zero-filled: one entry per day in the window.</summary>
public record AdminOverview(
    int Days, IReadOnlyList<OverviewDay> Daily, IReadOnlyList<ModelShare> ModelShare,
    int TotalMessages, int TotalTopics, long TotalTokens);

public record ModelSummary(
    string ModelId, int Replies, int Completed, int Stopped, int Failed,
    double? FailedShare, double? StoppedShare,
    long PromptTokens, long CompletionTokens,
    double? LatencyP50Ms, double? LatencyP95Ms, double? TtftP50Ms, double? TtftP95Ms,
    int Up, int Down, double? ThumbsUpShare);
```

- [ ] **Step 2: Write the failing aggregator tests** `Unit/ChatStatsAggregatorTests.cs`

```csharp
using Overflow.StatsService.Features.Chat;
using Overflow.StatsService.Models;

namespace Overflow.StatsService.Tests.Unit;

public class ChatStatsAggregatorTests
{
    private static readonly DateOnly D1 = new(2031, 6, 1);
    private static readonly DateOnly D2 = new(2031, 6, 2);
    private static readonly DateOnly D3 = new(2031, 6, 3);

    private static UserDailyChatStats User(DateOnly d, int messages, int topics, params (string Model, int Count)[] models) =>
        new()
        {
            Id = $"u:{d}", UserId = "u", Date = d, Messages = messages, TopicsCreated = topics,
            PromptTokens = messages * 10L, CompletionTokens = messages * 20L,
            ByModel = models.ToDictionary(x => x.Model, x => x.Count),
        };

    private static ModelDailyStats Model(string id, DateOnly d, int completed = 0, int stopped = 0, int failed = 0,
        int up = 0, int down = 0) =>
        new() { Id = $"{id}:{d}", ModelId = id, Date = d, Completed = completed, Stopped = stopped, Failed = failed, Up = up, Down = down };

    // ── user ──

    [Fact]
    public void SummarizeUser_SumsTotals_FavouriteModel_AndSkipsEmptyDays()
    {
        var docs = new[]
        {
            User(D1, 3, 1, ("a", 2), ("b", 1)),
            User(D2, 0, 2),
            User(D3, 4, 0, ("b", 4)),
        };

        var r = ChatStatsAggregator.SummarizeUser(docs, 365);

        Assert.Equal(365, r.Days);
        Assert.Equal(new UserTotals(Topics: 3, Messages: 7, PromptTokens: 70, CompletionTokens: 140, ActiveDays: 2), r.Totals);
        Assert.Equal("b", r.FavouriteModel); // a=2, b=5
        Assert.Equal([new DailyCount(D1, 3), new DailyCount(D3, 4)], r.Daily);
    }

    [Fact]
    public void SummarizeUser_FavouriteModelTieBreaksAlphabetically_AndIsNullWhenNoReplies()
    {
        var tie = ChatStatsAggregator.SummarizeUser([User(D1, 2, 0, ("zeta", 1), ("alpha", 1))], 30);
        var none = ChatStatsAggregator.SummarizeUser([], 30);

        Assert.Equal("alpha", tie.FavouriteModel);
        Assert.Null(none.FavouriteModel);
        Assert.Empty(none.Daily);
        Assert.Equal(new UserTotals(0, 0, 0, 0, 0), none.Totals);
    }

    // ── models ──

    [Fact]
    public void SummarizeModels_MergesDays_ComputesSharesAndPercentiles()
    {
        var d1 = Model("a", D1, completed: 6, stopped: 2, failed: 2, up: 3, down: 1);
        d1.LatencyBuckets[2] = 10; // (500, 1000]
        d1.TtftBuckets[0] = 10;    // (0, 250]
        d1.PromptTokens = 5;
        d1.CompletionTokens = 7;
        var d2 = Model("a", D2, completed: 4);
        d2.LatencyBuckets[2] = 10;

        var a = Assert.Single(ChatStatsAggregator.SummarizeModels([d1, d2]));

        Assert.Equal("a", a.ModelId);
        Assert.Equal(10, a.Completed);
        Assert.Equal(2, a.Stopped);
        Assert.Equal(2, a.Failed);
        Assert.Equal(12, a.Replies);               // completed + stopped (visible replies)
        Assert.Equal(2d / 14d, a.FailedShare);     // failed / (completed+stopped+failed)
        Assert.Equal(2d / 14d, a.StoppedShare);
        Assert.Equal(5, a.PromptTokens);
        Assert.Equal(7, a.CompletionTokens);
        Assert.Equal(750d, a.LatencyP50Ms);        // 20 samples in (500,1000]: rank 10 of 20
        Assert.Equal(975d, a.LatencyP95Ms);        // rank 19 of 20: 500 + 0.95 * 500
        Assert.Equal(125d, a.TtftP50Ms);          // 10 samples in (0,250]: rank 5 of 10
        Assert.Equal(3, a.Up);
        Assert.Equal(1, a.Down);
        Assert.Equal(0.75, a.ThumbsUpShare);
    }

    [Fact]
    public void SummarizeModels_ClampsNegativeRatingSums_AndReturnsNullsWithoutData()
    {
        var m = Model("b", D1, up: -2, down: -1);

        var b = Assert.Single(ChatStatsAggregator.SummarizeModels([m]));

        Assert.Equal(0, b.Up);
        Assert.Equal(0, b.Down);
        Assert.Null(b.ThumbsUpShare);
        Assert.Null(b.FailedShare);
        Assert.Null(b.LatencyP50Ms);
        Assert.Null(b.TtftP95Ms);
    }

    [Fact]
    public void SummarizeModels_OrdersByRepliesDescending()
    {
        var result = ChatStatsAggregator.SummarizeModels(
            [Model("few", D1, completed: 1), Model("many", D1, completed: 9), Model("many", D2, completed: 1)]);

        Assert.Equal(["many", "few"], result.Select(x => x.ModelId));
    }

    // ── overview / public ──

    [Fact]
    public void SummarizeOverview_ZeroFillsDays_AndJoinsDauGlobalsAndModelShare()
    {
        var globals = new[]
        {
            new GlobalDailyStats { Id = "1", Date = D1, Messages = 5, TopicsCreated = 2, PromptTokens = 100, CompletionTokens = 200 },
            new GlobalDailyStats { Id = "3", Date = D3, Messages = 1, TopicsCreated = 0, PromptTokens = 1, CompletionTokens = 2 },
        };
        var dau = new[] { D1, D1, D3 };
        var models = new[] { Model("a", D1, completed: 3), Model("b", D3, completed: 1, stopped: 1) };

        var r = ChatStatsAggregator.SummarizeOverview(globals, dau, models, D1, D3);

        Assert.Equal(3, r.Days);
        Assert.Equal([D1, D2, D3], r.Daily.Select(x => x.Date));
        Assert.Equal(new OverviewDay(D1, 2, 5, 2, 100, 200), r.Daily[0]);
        Assert.Equal(new OverviewDay(D2, 0, 0, 0, 0, 0), r.Daily[1]);
        Assert.Equal(new OverviewDay(D3, 1, 1, 0, 1, 2), r.Daily[2]);
        Assert.Equal(6, r.TotalMessages);
        Assert.Equal(2, r.TotalTopics);
        Assert.Equal(303, r.TotalTokens);
        Assert.Equal([new ModelShare("a", 3), new ModelShare("b", 2)], r.ModelShare);
    }

    [Fact]
    public void SummarizePublic_TakesTopFiveModels()
    {
        var globals = new[] { new GlobalDailyStats { Id = "1", Date = D1, Messages = 9, TopicsCreated = 4 } };
        var models = Enumerable.Range(1, 7).Select(i => Model($"m{i}", D1, completed: i)).ToArray();

        var r = ChatStatsAggregator.SummarizePublic(globals, models, 7);

        Assert.Equal(7, r.Days);
        Assert.Equal(4, r.Chats);
        Assert.Equal(9, r.Messages);
        Assert.Equal(["m7", "m6", "m5", "m4", "m3"], r.TopModels.Select(x => x.ModelId));
    }
}
```

- [ ] **Step 3: Write `Unit/DaysWindowTests.cs`**

```csharp
using Overflow.StatsService.Features.Chat;

namespace Overflow.StatsService.Tests.Unit;

public class DaysWindowTests
{
    [Theory]
    [InlineData(null, 7, 30, 7)]
    [InlineData(0, 7, 30, 7)]
    [InlineData(-3, 7, 30, 7)]
    [InlineData(10, 7, 30, 10)]
    [InlineData(31, 7, 30, 30)]
    public void Clamp(int? value, int @default, int max, int expected) =>
        Assert.Equal(expected, DaysWindow.Clamp(value, @default, max));

    [Fact]
    public void Range_IsInclusiveAndEndsToday()
    {
        var (start, end) = DaysWindow.Range(new DateOnly(2031, 6, 10), 7);

        Assert.Equal(new DateOnly(2031, 6, 4), start);
        Assert.Equal(new DateOnly(2031, 6, 10), end);
    }
}
```

- [ ] **Step 4: Run to verify RED**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~ChatStatsAggregatorTests|FullyQualifiedName~DaysWindowTests"`
Expected: build FAIL — `The name 'ChatStatsAggregator' does not exist`, `'DaysWindow' does not exist`.

- [ ] **Step 5: Implement** `Features/Chat/ChatStatsAggregator.cs`

```csharp
using Overflow.StatsService.Models;

namespace Overflow.StatsService.Features.Chat;

public static class DaysWindow
{
    public static int Clamp(int? value, int @default, int max) =>
        value is null or < 1 ? @default : Math.Min(value.Value, max);

    /// <summary>Inclusive window of <paramref name="days"/> days ending on <paramref name="today"/>.</summary>
    public static (DateOnly Start, DateOnly End) Range(DateOnly today, int days) => (today.AddDays(-(days - 1)), today);
}

/// <summary>Pure aggregation of stored documents into response DTOs.</summary>
public static class ChatStatsAggregator
{
    public static MyChatStats SummarizeUser(IReadOnlyCollection<UserDailyChatStats> docs, int days)
    {
        var byModel = new Dictionary<string, int>();
        foreach (var doc in docs)
        {
            foreach (var (model, count) in doc.ByModel)
            {
                byModel[model] = byModel.GetValueOrDefault(model) + count;
            }
        }

        var favourite = byModel
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => x.Key)
            .FirstOrDefault();

        var totals = new UserTotals(
            Topics: docs.Sum(d => d.TopicsCreated),
            Messages: docs.Sum(d => d.Messages),
            PromptTokens: docs.Sum(d => d.PromptTokens),
            CompletionTokens: docs.Sum(d => d.CompletionTokens),
            ActiveDays: docs.Count(d => d.Messages > 0));

        var daily = docs
            .Where(d => d.Messages > 0)
            .OrderBy(d => d.Date)
            .Select(d => new DailyCount(d.Date, d.Messages))
            .ToList();

        return new MyChatStats(days, totals, favourite, daily);
    }

    public static IReadOnlyList<ModelSummary> SummarizeModels(IEnumerable<ModelDailyStats> docs) =>
        docs.GroupBy(d => d.ModelId)
            .Select(g =>
            {
                var completed = g.Sum(d => d.Completed);
                var stopped = g.Sum(d => d.Stopped);
                var failed = g.Sum(d => d.Failed);
                var attempts = completed + stopped + failed;
                var up = Math.Max(0, g.Sum(d => d.Up));
                var down = Math.Max(0, g.Sum(d => d.Down));
                var latency = LatencyHistogram.Merge(g.Select(d => d.LatencyBuckets));
                var ttft = LatencyHistogram.Merge(g.Select(d => d.TtftBuckets));

                return new ModelSummary(
                    g.Key, completed + stopped, completed, stopped, failed,
                    Share(failed, attempts), Share(stopped, attempts),
                    g.Sum(d => d.PromptTokens), g.Sum(d => d.CompletionTokens),
                    LatencyHistogram.Percentile(latency, 0.5), LatencyHistogram.Percentile(latency, 0.95),
                    LatencyHistogram.Percentile(ttft, 0.5), LatencyHistogram.Percentile(ttft, 0.95),
                    up, down, Share(up, up + down));
            })
            .OrderByDescending(m => m.Replies)
            .ThenBy(m => m.ModelId, StringComparer.Ordinal)
            .ToList();

    public static AdminOverview SummarizeOverview(
        IReadOnlyCollection<GlobalDailyStats> globals, IEnumerable<DateOnly> activeUserDates,
        IReadOnlyCollection<ModelDailyStats> models, DateOnly start, DateOnly end)
    {
        var dauByDate = activeUserDates.GroupBy(d => d).ToDictionary(g => g.Key, g => g.Count());
        var globalByDate = globals.ToDictionary(g => g.Date);

        var daily = new List<OverviewDay>();
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            globalByDate.TryGetValue(d, out var g);
            daily.Add(new OverviewDay(
                d, dauByDate.GetValueOrDefault(d), g?.Messages ?? 0, g?.TopicsCreated ?? 0,
                g?.PromptTokens ?? 0, g?.CompletionTokens ?? 0));
        }

        return new AdminOverview(
            daily.Count, daily, ModelShares(models, int.MaxValue),
            daily.Sum(x => x.Messages), daily.Sum(x => x.TopicsCreated), daily.Sum(x => x.PromptTokens + x.CompletionTokens));
    }

    public static PublicChatStats SummarizePublic(
        IReadOnlyCollection<GlobalDailyStats> globals, IReadOnlyCollection<ModelDailyStats> models, int days) =>
        new(days, globals.Sum(g => g.TopicsCreated), globals.Sum(g => g.Messages), ModelShares(models, 5));

    private static IReadOnlyList<ModelShare> ModelShares(IEnumerable<ModelDailyStats> models, int take) =>
        models.GroupBy(m => m.ModelId)
            .Select(g => new ModelShare(g.Key, g.Sum(m => m.Completed + m.Stopped)))
            .Where(s => s.Messages > 0)
            .OrderByDescending(s => s.Messages)
            .ThenBy(s => s.ModelId, StringComparer.Ordinal)
            .Take(take)
            .ToList();

    private static double? Share(int part, int whole) => whole == 0 ? null : (double)part / whole;
}
```

- [ ] **Step 6: Run to verify GREEN**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~ChatStatsAggregatorTests|FullyQualifiedName~DaysWindowTests"`
Expected: `Passed!  - Failed: 0, Passed: 13, Skipped: 0`.

- [ ] **Step 7: Commit**

```bash
git add Overflow.StatsService/Features/Chat tests/Overflow.StatsService.Tests/Unit
git commit -m "feat(stats): add chat stats DTOs and pure aggregation"
```

---

### Task 9: Queries, controller, auth wiring, public cache (Model: Sonnet)

**Files:**
- Modify: `Overflow.Common/CacheConstants.cs`
- Create: `Overflow.StatsService/Features/Chat/Queries/ChatStatsQueries.cs`
- Create: `Overflow.StatsService/Controllers/ChatStatsController.cs`
- Modify: `Overflow.StatsService/Program.cs` (full replacement below)
- Create: `tests/Overflow.StatsService.Tests/Infrastructure/FixedTimeProvider.cs`
- Test: `tests/Overflow.StatsService.Tests/Unit/ChatStatsControllerAuthTests.cs`
- Test: `tests/Overflow.StatsService.Tests/Integration/ChatStatsQueryTests.cs`

- [ ] **Step 1: Add cache constants** — in `Overflow.Common/CacheConstants.cs` add to `CacheKeys`:

```csharp
    public static string ChatPublic(int days) => $"stats:chat-public:{days}";
```
and to `CacheTags`:
```csharp
    public const string ChatPublic = "chat-public";
```

- [ ] **Step 2: `Infrastructure/FixedTimeProvider.cs`** (test project)

```csharp
namespace Overflow.StatsService.Tests.Infrastructure;

public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
```

- [ ] **Step 3: Write the failing auth-contract test** `Unit/ChatStatsControllerAuthTests.cs`

```csharp
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Overflow.StatsService.Controllers;

namespace Overflow.StatsService.Tests.Unit;

public class ChatStatsControllerAuthTests
{
    private static MethodInfo Action(string name) =>
        typeof(ChatStatsController).GetMethod(name) ?? throw new InvalidOperationException(name);

    [Fact]
    public void Public_IsAnonymous() =>
        Assert.NotNull(Action(nameof(ChatStatsController.GetPublic)).GetCustomAttribute<AllowAnonymousAttribute>());

    [Fact]
    public void Me_RequiresAuthentication_ButNotAdmin()
    {
        var attr = Action(nameof(ChatStatsController.GetMe)).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Null(attr.Roles);
    }

    [Theory]
    [InlineData(nameof(ChatStatsController.GetAdminOverview))]
    [InlineData(nameof(ChatStatsController.GetAdminModels))]
    public void AdminEndpoints_RequireAdminRole(string name)
    {
        var attr = Action(name).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Equal("admin", attr.Roles);
    }

    [Fact]
    public void ControllerItself_HasNoBlanketAuthorize() =>
        Assert.Null(typeof(ChatStatsController).GetCustomAttribute<AuthorizeAttribute>());
}
```

- [ ] **Step 4: Write the failing query tests** `Integration/ChatStatsQueryTests.cs`

```csharp
using Overflow.StatsService.Features.Chat;
using Overflow.StatsService.Features.Chat.Queries;
using Overflow.StatsService.Models;
using Overflow.StatsService.Tests.Infrastructure;
using ZiggyCreatures.Caching.Fusion;

namespace Overflow.StatsService.Tests.Integration;

/// <summary>Each test seeds its own non-overlapping date window (distinct months of 2032) so shared-DB tests never collide.</summary>
[Collection(MartenCollection.Name)]
public class ChatStatsQueryTests(MartenFixture fx)
{
    private static FixedTimeProvider Now(DateOnly day) => new(new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero));

    private async Task Seed(params object[] docs)
    {
        await using var s = fx.Store.LightweightSession();
        foreach (var d in docs)
        {
            s.Store(d);
        }

        await s.SaveChangesAsync();
    }

    [DockerFact]
    public async Task MyStats_ReturnsOnlyTheCallersDocsInsideTheWindow()
    {
        var today = new DateOnly(2032, 2, 10);
        var me = $"u-{Guid.NewGuid():N}";
        var other = $"u-{Guid.NewGuid():N}";
        await Seed(
            new UserDailyChatStats { Id = ChatStatsIds.UserDaily(me, today), UserId = me, Date = today, Messages = 3, ByModel = { ["a"] = 3 } },
            new UserDailyChatStats { Id = ChatStatsIds.UserDaily(me, today.AddDays(-40)), UserId = me, Date = today.AddDays(-40), Messages = 9, ByModel = { ["b"] = 9 } },
            new UserDailyChatStats { Id = ChatStatsIds.UserDaily(other, today), UserId = other, Date = today, Messages = 5 });

        await using var q = fx.Store.QuerySession();
        var r = await new GetMyChatStatsHandler(q, Now(today)).Handle(new GetMyChatStatsQuery(me, 30), default);

        Assert.Equal(3, r.Totals.Messages);
        Assert.Equal("a", r.FavouriteModel);
        Assert.Single(r.Daily);
    }

    [DockerFact]
    public async Task AdminOverview_ZeroFillsAndCountsDau()
    {
        var today = new DateOnly(2032, 4, 10);
        var u1 = $"u-{Guid.NewGuid():N}";
        var u2 = $"u-{Guid.NewGuid():N}";
        await Seed(
            new GlobalDailyStats { Id = ChatStatsIds.GlobalDaily(today), Date = today, Messages = 4, TopicsCreated = 1 },
            new DailyActiveUser { Id = ChatStatsIds.ActiveUser(u1, today), UserId = u1, Date = today },
            new DailyActiveUser { Id = ChatStatsIds.ActiveUser(u2, today), UserId = u2, Date = today });

        await using var q = fx.Store.QuerySession();
        var r = await new GetAdminOverviewHandler(q, Now(today)).Handle(new GetAdminOverviewQuery(7), default);

        Assert.Equal(7, r.Daily.Count);
        Assert.Equal(2, r.Daily[^1].ActiveUsers);
        Assert.Equal(4, r.Daily[^1].Messages);
        Assert.Equal(0, r.Daily[0].Messages);
    }

    [DockerFact]
    public async Task AdminModels_SummarisesPerModel()
    {
        var today = new DateOnly(2032, 6, 10);
        var model = $"m-{Guid.NewGuid():N}";
        var doc = new ModelDailyStats { Id = ChatStatsIds.ModelDaily(model, today), ModelId = model, Date = today, Completed = 3, Failed = 1, Up = 2 };
        doc.LatencyBuckets[2] = 3;
        await Seed(doc);

        await using var q = fx.Store.QuerySession();
        var r = await new GetAdminModelsHandler(q, Now(today)).Handle(new GetAdminModelsQuery(30), default);

        var m = r.Single(x => x.ModelId == model);
        Assert.Equal(3, m.Replies);
        Assert.Equal(0.25, m.FailedShare);
        Assert.NotNull(m.LatencyP50Ms);
    }

    [DockerFact]
    public async Task PublicStats_AreCachedForTheTtl()
    {
        var today = new DateOnly(2032, 8, 10);
        var model = $"m-{Guid.NewGuid():N}";
        await Seed(
            new GlobalDailyStats { Id = ChatStatsIds.GlobalDaily(today), Date = today, Messages = 2, TopicsCreated = 1 },
            new ModelDailyStats { Id = ChatStatsIds.ModelDaily(model, today), ModelId = model, Date = today, Completed = 2 });
        using var cache = new FusionCache(new FusionCacheOptions { DefaultEntryOptions = new FusionCacheEntryOptions(TimeSpan.FromMinutes(5)) });

        PublicChatStats first;
        await using (var q = fx.Store.QuerySession())
        {
            first = await new GetPublicChatStatsHandler(q, cache, Now(today)).Handle(new GetPublicChatStatsQuery(7), default);
        }

        await Seed(new GlobalDailyStats { Id = ChatStatsIds.GlobalDaily(today), Date = today, Messages = 99, TopicsCreated = 9 });

        PublicChatStats second;
        await using (var q = fx.Store.QuerySession())
        {
            second = await new GetPublicChatStatsHandler(q, cache, Now(today)).Handle(new GetPublicChatStatsQuery(7), default);
        }

        Assert.Equal(2, first.Messages);
        Assert.Equal(first, second); // served from cache, not the updated document
    }
}
```

- [ ] **Step 5: Run to verify RED**

Run: `dotnet test tests/Overflow.StatsService.Tests --filter "FullyQualifiedName~ChatStatsControllerAuthTests|FullyQualifiedName~ChatStatsQueryTests"`
Expected: build FAIL — `'ChatStatsController' could not be found`, `'GetMyChatStatsHandler' could not be found`.

- [ ] **Step 6: Implement queries** `Features/Chat/Queries/ChatStatsQueries.cs`

```csharp
using CommandFlow;
using Marten;
using Overflow.Common;
using Overflow.StatsService.Models;
using ZiggyCreatures.Caching.Fusion;

namespace Overflow.StatsService.Features.Chat.Queries;

// ─── Personal stats (profile) ───────────────────────────────────────────

public record GetMyChatStatsQuery(string UserId, int Days) : IQuery<MyChatStats>;

public class GetMyChatStatsHandler(IQuerySession session, TimeProvider time)
    : IRequestHandler<GetMyChatStatsQuery, MyChatStats>
{
    public async Task<MyChatStats> Handle(GetMyChatStatsQuery request, CancellationToken cancellationToken)
    {
        var (start, end) = DaysWindow.Range(DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), request.Days);
        var docs = await session.Query<UserDailyChatStats>()
            .Where(x => x.UserId == request.UserId && x.Date >= start && x.Date <= end)
            .ToListAsync(cancellationToken);
        return ChatStatsAggregator.SummarizeUser(docs, request.Days);
    }
}

// ─── Admin overview ─────────────────────────────────────────────────────

public record GetAdminOverviewQuery(int Days) : IQuery<AdminOverview>;

public class GetAdminOverviewHandler(IQuerySession session, TimeProvider time)
    : IRequestHandler<GetAdminOverviewQuery, AdminOverview>
{
    public async Task<AdminOverview> Handle(GetAdminOverviewQuery request, CancellationToken cancellationToken)
    {
        var (start, end) = DaysWindow.Range(DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), request.Days);
        var globals = await session.Query<GlobalDailyStats>()
            .Where(x => x.Date >= start && x.Date <= end)
            .ToListAsync(cancellationToken);
        var dau = await session.Query<DailyActiveUser>()
            .Where(x => x.Date >= start && x.Date <= end)
            .Select(x => x.Date)
            .ToListAsync(cancellationToken);
        var models = await session.Query<ModelDailyStats>()
            .Where(x => x.Date >= start && x.Date <= end)
            .ToListAsync(cancellationToken);
        return ChatStatsAggregator.SummarizeOverview(globals, dau, models, start, end);
    }
}

// ─── Admin models ───────────────────────────────────────────────────────

public record GetAdminModelsQuery(int Days) : IQuery<IReadOnlyList<ModelSummary>>;

public class GetAdminModelsHandler(IQuerySession session, TimeProvider time)
    : IRequestHandler<GetAdminModelsQuery, IReadOnlyList<ModelSummary>>
{
    public async Task<IReadOnlyList<ModelSummary>> Handle(GetAdminModelsQuery request, CancellationToken cancellationToken)
    {
        var (start, end) = DaysWindow.Range(DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), request.Days);
        var models = await session.Query<ModelDailyStats>()
            .Where(x => x.Date >= start && x.Date <= end)
            .ToListAsync(cancellationToken);
        return ChatStatsAggregator.SummarizeModels(models);
    }
}

// ─── Public aggregates (anonymous, cached 5 min) ────────────────────────

public record GetPublicChatStatsQuery(int Days) : IQuery<PublicChatStats>;

public class GetPublicChatStatsHandler(IQuerySession session, IFusionCache cache, TimeProvider time)
    : IRequestHandler<GetPublicChatStatsQuery, PublicChatStats>
{
    public async Task<PublicChatStats> Handle(GetPublicChatStatsQuery request, CancellationToken cancellationToken)
    {
        // Duration = FusionCache:DurationSeconds (300 s = 5 min). Deliberately NOT invalidated per event.
        return (await cache.GetOrSetAsync(CacheKeys.ChatPublic(request.Days), async _ =>
        {
            var (start, end) = DaysWindow.Range(DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime), request.Days);
            var globals = await session.Query<GlobalDailyStats>()
                .Where(x => x.Date >= start && x.Date <= end)
                .ToListAsync(cancellationToken);
            var models = await session.Query<ModelDailyStats>()
                .Where(x => x.Date >= start && x.Date <= end)
                .ToListAsync(cancellationToken);
            return ChatStatsAggregator.SummarizePublic(globals, models, request.Days);
        }, tags: [CacheTags.ChatPublic]))!;
    }
}
```

- [ ] **Step 7: Implement the controller** `Controllers/ChatStatsController.cs`

```csharp
using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.Common.CommonExtensions;
using Overflow.StatsService.Features.Chat;
using Overflow.StatsService.Features.Chat.Queries;

namespace Overflow.StatsService.Controllers;

/// <summary>Chat statistics. Same route prefix as <see cref="StatsController"/> (Q&amp;A endpoints stay anonymous).</summary>
[ApiController]
[Route("stats")]
public class ChatStatsController(ISender sender) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("chat/public")]
    public async Task<ActionResult<PublicChatStats>> GetPublic([FromQuery] int? days)
        => Ok(await sender.Send(new GetPublicChatStatsQuery(DaysWindow.Clamp(days, 7, 30))));

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<MyChatStats>> GetMe([FromQuery] int? days)
        => Ok(await sender.Send(new GetMyChatStatsQuery(User.GetRequiredUserId(), DaysWindow.Clamp(days, 365, 366))));

    [Authorize(Roles = "admin")]
    [HttpGet("admin/overview")]
    public async Task<ActionResult<AdminOverview>> GetAdminOverview([FromQuery] int? days)
        => Ok(await sender.Send(new GetAdminOverviewQuery(DaysWindow.Clamp(days, 30, 90))));

    [Authorize(Roles = "admin")]
    [HttpGet("admin/models")]
    public async Task<ActionResult<IReadOnlyList<ModelSummary>>> GetAdminModels([FromQuery] int? days)
        => Ok(await sender.Send(new GetAdminModelsQuery(DaysWindow.Clamp(days, 30, 90))));
}
```

- [ ] **Step 8: Replace `Overflow.StatsService/Program.cs`** (adds Keycloak auth + TimeProvider; the Q&A Marten config is kept verbatim)

```csharp
using JasperFx.Events;
using JasperFx.Events.Projections;
using Marten;
using Overflow.Common.CommonExtensions;
using Overflow.Contracts;
using Overflow.ServiceDefaults;
using Overflow.StatsService.Extensions;
using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.Models;
using Overflow.StatsService.Projections;

var builder = WebApplication.CreateBuilder(args);

builder.AddEnvVariablesAndConfigureSecrets();
builder.ConfigureKeycloakFromSettings();
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.AddServiceDefaults();
builder.AddKeyCloakAuthentication();
builder.Services.AddCommandFlow(typeof(Program).Assembly);
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddHealthChecks()
    .AddRabbitMqHealthCheck();

await builder.UseWolverineWithRabbitMqAsync(opts => { opts.ApplicationAssembly = typeof(Program).Assembly; });

var connString = builder.Configuration.GetConnectionString("statDb")!;
await connString.EnsurePostgresDatabaseExistsAsync();
builder.Services.AddSingleton(new StatsWriteGate(connString));

builder.Services.AddMarten(opts =>
{
    opts.Connection(connString);
    opts.Events.StreamIdentity = StreamIdentity.AsString;
    opts.Events.AddEventType<QuestionCreated>();
    opts.Events.AddEventType<UserReputationChanged>();

    opts.Schema.For<TagDailyUsage>()
        .Index(x => x.Tag)
        .Index(x => x.Date);

    opts.Schema.For<UserReputationChanged>()
        .Index(x => x.UserId)
        .Index(x => x.Occurred);

    opts.Projections.Add(new TrendingTagsProjection(), ProjectionLifecycle.Inline);
    opts.Projections.Add(new TopUsersProjection(), ProjectionLifecycle.Inline);

    opts.ConfigureChatStats();
}).UseLightweightSessions();

builder.AddFusionCacheWithRedis();

var app = builder.Build();

if (!app.Environment.IsProduction())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapDefaultEndpoints();

app.Run();
```

- [ ] **Step 9: Run tests to verify GREEN**

Run: `dotnet test tests/Overflow.StatsService.Tests`
Expected (Docker): `Passed!  - Failed: 0, Passed: <all>, Skipped: 0`. Without Docker: unit tests pass, Docker tests `Skipped` (flag).

- [ ] **Step 10: Smoke-check authorization at runtime (Docker/Aspire optional)** — if the Aspire stack is running (`cd Overflow.AppHost && dotnet run`, gateway `:8001`):

Run: `curl -s -o /dev/null -w "%{http_code}\n" http://localhost:8001/stats/chat/public` → Expected `200`
Run: `curl -s -o /dev/null -w "%{http_code}\n" http://localhost:8001/stats/me` → Expected `401`
Run: `curl -s -o /dev/null -w "%{http_code}\n" http://localhost:8001/stats/admin/overview` → Expected `401`
Run: `curl -s -o /dev/null -w "%{http_code}\n" http://localhost:8001/stats/trending-tags` → Expected `200` (Q&A endpoint still anonymous). If the stack is not run, report "not verified at runtime".

- [ ] **Step 11: Commit**

```bash
git add Overflow.Common Overflow.StatsService tests/Overflow.StatsService.Tests
git commit -m "feat(stats): add authenticated chat stats endpoints with cached public aggregate"
```

---

### Task 10: AppHost Keycloak reference, docs, infra verification (Model: Haiku)

**Files:**
- Modify: `Overflow.AppHost/AppHost.cs`
- Modify: `Overflow.StatsService/README.md`
- Verify only (no change expected): `k8s/base/stats-svc/deployment.yaml`, `k8s/overlays/{staging,production}/ingress.yaml`, `Overflow.StatsService/appsettings*.json`

- [ ] **Step 1: AppHost** — change the `statService` block to:

```csharp
var statService = builder.AddDotnetProject("stat-svc", "../Overflow.StatsService")
    .WithReference(keycloak)
    .WithReference(statDb)
    .WithReference(rabbitmq)
    .WithReference(redis, "stat-redis")
    .WaitFor(keycloak)
    .WaitFor(statDb)
    .WaitFor(rabbitmq)
    .WaitFor(redis);
```

- [ ] **Step 2: Verify infra needs no change** — run each and confirm the expectation:

Run: `grep -c '"KeycloakOptions"' Overflow.StatsService/appsettings.json Overflow.StatsService/appsettings.Staging.json Overflow.StatsService/appsettings.Production.json`
Expected: each file `:1`.

Run: `grep -n "ASPNETCORE_ENVIRONMENT\|INFISICAL_PROJECT_ID\|overflow-infra-config" k8s/base/stats-svc/deployment.yaml k8s/base/profile-svc/deployment.yaml`
Expected: both files contain the same three markers (stats-svc is wired like the already-authenticated profile-svc, so no env/secret additions are needed).

Run: `grep -n "path: /api/stats" -B14 k8s/overlays/staging/ingress.yaml | grep -c "proxy-buffering"`
Expected: `0` (stats responses are small JSON; no streaming settings needed). Ingress forwards `Authorization` by default.

If any expectation fails, STOP and report instead of editing infra.

- [ ] **Step 3: README** — in `Overflow.StatsService/README.md` change the **Auth** row of the Overview table to:

```
| **Auth**      | Keycloak JWT. Chat endpoints: `/stats/chat/public` anonymous (cached 5 min), `/stats/me` any signed-in user, `/stats/admin/*` role `admin`. Q&A endpoints stay anonymous. |
```
and append this section before "Project Structure":

```markdown
## Chat statistics

Events consumed (appended to the stream with id = userId by `ChatEventsHandler`): `ChatMessageCompleted`, `ChatTopicCreated`, `ChatTopicDeleted`, `ChatMessageRated`.

`ChatStatsProjection` (inline) maintains `UserDailyChatStats`, `ModelDailyStats` (latency/TTFT histograms, ratings with −previous/+current), `DailyActiveUser`, `GlobalDailyStats`. Mutation logic is pure (`ChatStatsApplier`); percentiles are estimated from fixed histogram buckets (`LatencyHistogram`).

| Method | Route | Auth |
|---|---|---|
| `GET` | `/stats/chat/public?days=7` | anonymous, FusionCache 5 min |
| `GET` | `/stats/me?days=365` | signed-in (own data only) |
| `GET` | `/stats/admin/overview?days=30` | role `admin` |
| `GET` | `/stats/admin/models?days=30` | role `admin` |

Intake is serialised by `StatsWriteGate` (Postgres advisory lock) so concurrent handlers never lose updates. On `UserDeleted`, the user's `UserDailyChatStats` + `DailyActiveUser` documents are deleted and the stream archived; model/global aggregates are kept.
```

- [ ] **Step 4: Build**

Run: `dotnet build Overflow.AppHost Overflow.StatsService`
Expected: `Build succeeded.`

- [ ] **Step 5: Commit**

```bash
git add Overflow.AppHost/AppHost.cs Overflow.StatsService/README.md
git commit -m "build: reference Keycloak from stats-svc in AppHost and document chat stats"
```

---

### Task 11: Backend checkpoint (Model: Haiku)

- [ ] **Step 1: Build the whole solution**

Run: `dotnet build Overflow.slnx --configuration Release`
Expected: `Build succeeded.` `0 Error(s)`.

- [ ] **Step 2: Run the StatsService tests and the pre-existing suites**

Run: `dotnet test tests/Overflow.StatsService.Tests --configuration Release`
Run: `dotnet test tests/Overflow.UnitTests --configuration Release`
Expected: `Failed: 0` in both. Report the passed/skipped counts verbatim; if Docker was unavailable, state "N Docker-gated StatsService tests SKIPPED" prominently.

- [ ] **Step 3: No commit** (nothing changed). Report output.

---

# Part B — Webapp

> Run all `npm` commands from `webapp/`. `node_modules` is expected to exist; if not, `npm ci` first.

### Task 12: Recharts dependency, zod schemas, response parser, server actions (Model: Haiku)

**Files:**
- Modify: `webapp/package.json`, `webapp/package-lock.json`
- Create: `webapp/src/lib/schemas/chat-stats.ts`
- Create: `webapp/src/lib/stats/parse.ts`
- Create: `webapp/src/lib/actions/stats-actions.ts`
- Test: `webapp/src/lib/schemas/chat-stats.test.ts`
- Test: `webapp/src/lib/stats/parse.test.ts`

- [ ] **Step 1: Install Recharts**

Run: `cd webapp && npm install recharts`
Expected: `added N packages`; `grep '"recharts"' package.json` prints a `^3.x` entry. (Recharts 3 supports React 19; if npm reports an unresolved peer-dependency conflict on `react`, re-run with `--legacy-peer-deps` and report it.)

- [ ] **Step 2: Write the failing schema test** `src/lib/schemas/chat-stats.test.ts`

```ts
import {describe, expect, it} from "vitest";
import {
    adminModelsSchema,
    adminOverviewSchema,
    myChatStatsSchema,
    publicChatStatsSchema,
} from "./chat-stats";

describe("chat stats schemas", () => {
    it("parses /stats/me including a null favourite model", () => {
        const parsed = myChatStatsSchema.parse({
            days: 365,
            totals: {topics: 1, messages: 2, promptTokens: 30, completionTokens: 40, activeDays: 1},
            favouriteModel: null,
            daily: [{date: "2031-01-05", messages: 2}],
        });
        expect(parsed.favouriteModel).toBeNull();
        expect(parsed.daily[0].messages).toBe(2);
    });

    it("rejects a malformed date", () => {
        const result = myChatStatsSchema.safeParse({
            days: 1,
            totals: {topics: 0, messages: 0, promptTokens: 0, completionTokens: 0, activeDays: 0},
            favouriteModel: null,
            daily: [{date: "05/01/2031", messages: 2}],
        });
        expect(result.success).toBe(false);
    });

    it("parses the public aggregate", () => {
        const parsed = publicChatStatsSchema.parse({
            days: 7, chats: 3, messages: 9, topModels: [{modelId: "qwen3.5:4b", messages: 9}],
        });
        expect(parsed.topModels[0].modelId).toBe("qwen3.5:4b");
    });

    it("parses the admin overview", () => {
        const parsed = adminOverviewSchema.parse({
            days: 1,
            daily: [{date: "2031-01-05", activeUsers: 1, messages: 2, topicsCreated: 1, promptTokens: 3, completionTokens: 4}],
            modelShare: [{modelId: "a", messages: 2}],
            totalMessages: 2, totalTopics: 1, totalTokens: 7,
        });
        expect(parsed.totalTokens).toBe(7);
    });

    it("parses admin models with nullable percentiles", () => {
        const parsed = adminModelsSchema.parse([{
            modelId: "a", replies: 0, completed: 0, stopped: 0, failed: 0,
            failedShare: null, stoppedShare: null, promptTokens: 0, completionTokens: 0,
            latencyP50Ms: null, latencyP95Ms: null, ttftP50Ms: null, ttftP95Ms: null,
            up: 0, down: 0, thumbsUpShare: null,
        }]);
        expect(parsed[0].latencyP50Ms).toBeNull();
    });
});
```

- [ ] **Step 3: Run to verify RED**

Run: `cd webapp && npx vitest run src/lib/schemas/chat-stats.test.ts`
Expected: FAIL — `Failed to resolve import "./chat-stats"`.

- [ ] **Step 4: Implement the schemas** `src/lib/schemas/chat-stats.ts`

```ts
import {z} from "zod";

const isoDate = z.string().regex(/^\d{4}-\d{2}-\d{2}$/);

export const dailyCountSchema = z.object({date: isoDate, messages: z.number()});

export const myChatStatsSchema = z.object({
    days: z.number(),
    totals: z.object({
        topics: z.number(),
        messages: z.number(),
        promptTokens: z.number(),
        completionTokens: z.number(),
        activeDays: z.number(),
    }),
    favouriteModel: z.string().nullable(),
    daily: z.array(dailyCountSchema),
});

export const modelShareSchema = z.object({modelId: z.string(), messages: z.number()});

export const publicChatStatsSchema = z.object({
    days: z.number(),
    chats: z.number(),
    messages: z.number(),
    topModels: z.array(modelShareSchema),
});

export const adminOverviewSchema = z.object({
    days: z.number(),
    daily: z.array(z.object({
        date: isoDate,
        activeUsers: z.number(),
        messages: z.number(),
        topicsCreated: z.number(),
        promptTokens: z.number(),
        completionTokens: z.number(),
    })),
    modelShare: z.array(modelShareSchema),
    totalMessages: z.number(),
    totalTopics: z.number(),
    totalTokens: z.number(),
});

export const modelSummarySchema = z.object({
    modelId: z.string(),
    replies: z.number(),
    completed: z.number(),
    stopped: z.number(),
    failed: z.number(),
    failedShare: z.number().nullable(),
    stoppedShare: z.number().nullable(),
    promptTokens: z.number(),
    completionTokens: z.number(),
    latencyP50Ms: z.number().nullable(),
    latencyP95Ms: z.number().nullable(),
    ttftP50Ms: z.number().nullable(),
    ttftP95Ms: z.number().nullable(),
    up: z.number(),
    down: z.number(),
    thumbsUpShare: z.number().nullable(),
});

export const adminModelsSchema = z.array(modelSummarySchema);

export type DailyCount = z.infer<typeof dailyCountSchema>;
export type MyChatStats = z.infer<typeof myChatStatsSchema>;
export type ModelShare = z.infer<typeof modelShareSchema>;
export type PublicChatStats = z.infer<typeof publicChatStatsSchema>;
export type AdminOverview = z.infer<typeof adminOverviewSchema>;
export type ModelSummary = z.infer<typeof modelSummarySchema>;
```

- [ ] **Step 5: Write the failing parser test** `src/lib/stats/parse.test.ts`

```ts
import {describe, expect, it} from "vitest";
import {z} from "zod";
import {parseStatsResponse} from "./parse";

const schema = z.object({n: z.number()});

describe("parseStatsResponse", () => {
    it("passes errors through untouched", () => {
        const res = parseStatsResponse({data: null, error: {message: "nope", status: 403}}, schema);
        expect(res).toEqual({data: null, error: {message: "nope", status: 403}});
    });

    it("returns validated data", () => {
        expect(parseStatsResponse({data: {n: 1}}, schema)).toEqual({data: {n: 1}});
    });

    it("turns an unexpected shape into a 502 error", () => {
        const res = parseStatsResponse({data: {n: "x"}}, schema);
        expect(res.data).toBeNull();
        expect(res.error?.status).toBe(502);
    });

    it("treats empty data without error as an invalid response", () => {
        const res = parseStatsResponse({data: null}, schema);
        expect(res.error?.status).toBe(502);
    });
});
```

- [ ] **Step 6: Implement** `src/lib/stats/parse.ts`

```ts
import type {z} from "zod";
import type {FetchResponse} from "@/lib/types";

/** Validates a backend response against a zod schema; shape drift becomes a 502-style error instead of a crash. */
export function parseStatsResponse<S extends z.ZodType>(
    res: FetchResponse<unknown>,
    schema: S,
): FetchResponse<z.infer<S>> {
    if (res.error) return {data: null, error: res.error};

    const parsed = schema.safeParse(res.data);
    if (!parsed.success) {
        return {data: null, error: {message: "Unexpected statistics response", status: 502}};
    }
    return {data: parsed.data};
}
```

- [ ] **Step 7: Implement the server actions** `src/lib/actions/stats-actions.ts`

```ts
'use server';

import {fetchClient} from "@/lib/fetchClient";
import {
    adminModelsSchema,
    adminOverviewSchema,
    myChatStatsSchema,
    publicChatStatsSchema,
    type AdminOverview,
    type ModelSummary,
    type MyChatStats,
    type PublicChatStats,
} from "@/lib/schemas/chat-stats";
import {parseStatsResponse} from "@/lib/stats/parse";
import type {FetchResponse} from "@/lib/types";

export async function getMyChatStats(days = 365): Promise<FetchResponse<MyChatStats>> {
    return parseStatsResponse(await fetchClient<unknown>(`/stats/me?days=${days}`, 'GET'), myChatStatsSchema);
}

/** Anonymous aggregate; the backend caches it for 5 minutes, so Next may too. */
export async function getPublicChatStats(days = 7): Promise<FetchResponse<PublicChatStats>> {
    return parseStatsResponse(
        await fetchClient<unknown>(`/stats/chat/public?days=${days}`, 'GET', {next: {revalidate: 300}}),
        publicChatStatsSchema,
    );
}

export async function getAdminOverview(days = 30): Promise<FetchResponse<AdminOverview>> {
    return parseStatsResponse(await fetchClient<unknown>(`/stats/admin/overview?days=${days}`, 'GET'), adminOverviewSchema);
}

export async function getAdminModels(days = 30): Promise<FetchResponse<ModelSummary[]>> {
    return parseStatsResponse(await fetchClient<unknown>(`/stats/admin/models?days=${days}`, 'GET'), adminModelsSchema);
}
```

- [ ] **Step 8: Run to verify GREEN**

Run: `cd webapp && npx vitest run src/lib/schemas/chat-stats.test.ts src/lib/stats/parse.test.ts`
Expected: `Test Files  2 passed`, `Tests  9 passed`.

Run: `cd webapp && npx tsc --noEmit`
Expected: no output (exit 0).

- [ ] **Step 9: Commit**

```bash
git add webapp/package.json webapp/package-lock.json webapp/src/lib
git commit -m "feat(webapp): add chat stats schemas, parser and server actions"
```

---

### Task 13: Pure webapp helpers — heatmap, formatters, chart colours (Model: Haiku)

**Files:**
- Create: `webapp/src/lib/stats/heatmap.ts`, `webapp/src/lib/stats/format.ts`, `webapp/src/lib/stats/chartColors.ts`
- Test: `webapp/src/lib/stats/heatmap.test.ts`, `webapp/src/lib/stats/format.test.ts`

- [ ] **Step 1: Write the failing heatmap test** `src/lib/stats/heatmap.test.ts`

```ts
import {describe, expect, it} from "vitest";
import {buildHeatmap} from "./heatmap";

// 2026-12-09 is a Wednesday (getUTCDay() === 3).
const END = "2026-12-09";

describe("buildHeatmap", () => {
    it("builds `weeks` columns of 7 cells, Sunday first", () => {
        const grid = buildHeatmap([], END, 2);
        expect(grid).toHaveLength(2);
        expect(grid.every(col => col.length === 7)).toBe(true);
        expect(grid[0][0]?.date).toBe("2026-11-29"); // Sunday
    });

    it("ends on the end date and pads the rest of the last week with null", () => {
        const last = buildHeatmap([], END, 2)[1];
        expect(last[3]?.date).toBe(END);
        expect(last.slice(4)).toEqual([null, null, null]);
    });

    it("scales levels against the busiest day, zero stays level 0", () => {
        const grid = buildHeatmap(
            [{date: "2026-12-09", messages: 10}, {date: "2026-12-08", messages: 1}, {date: "2026-12-07", messages: 5}],
            END, 2,
        );
        const byDate = new Map(grid.flat().flatMap(c => (c ? [[c.date, c] as const] : [])));
        expect(byDate.get("2026-12-09")).toMatchObject({messages: 10, level: 4});
        expect(byDate.get("2026-12-08")).toMatchObject({messages: 1, level: 1});
        expect(byDate.get("2026-12-07")).toMatchObject({messages: 5, level: 2});
        expect(byDate.get("2026-12-06")).toMatchObject({messages: 0, level: 0});
    });

    it("defaults to 53 weeks", () => {
        expect(buildHeatmap([], END)).toHaveLength(53);
    });
});
```

- [ ] **Step 2: Write the failing format test** `src/lib/stats/format.test.ts`

```ts
import {describe, expect, it} from "vitest";
import {formatCompact, formatMs, formatPercent} from "./format";

describe("format helpers", () => {
    it("compacts big numbers", () => {
        expect(formatCompact(0)).toBe("0");
        expect(formatCompact(950)).toBe("950");
        expect(formatCompact(1234)).toBe("1.2K");
        expect(formatCompact(2_500_000)).toBe("2.5M");
    });

    it("formats milliseconds", () => {
        expect(formatMs(null)).toBe("—");
        expect(formatMs(820.4)).toBe("820 ms");
        expect(formatMs(1500)).toBe("1.5 s");
        expect(formatMs(65_000)).toBe("65 s");
    });

    it("formats shares as percentages", () => {
        expect(formatPercent(null)).toBe("—");
        expect(formatPercent(0.1428)).toBe("14%");
        expect(formatPercent(1)).toBe("100%");
    });
});
```

- [ ] **Step 3: Run to verify RED**

Run: `cd webapp && npx vitest run src/lib/stats`
Expected: FAIL — `Failed to resolve import "./heatmap"` / `"./format"`.

- [ ] **Step 4: Implement** `src/lib/stats/heatmap.ts`

```ts
export type HeatmapLevel = 0 | 1 | 2 | 3 | 4;
export type HeatmapCell = {date: string; messages: number; level: HeatmapLevel} | null;

const DAY_MS = 86_400_000;

function toIso(ms: number): string {
    return new Date(ms).toISOString().slice(0, 10);
}

/**
 * GitHub-style grid: `weeks` columns × 7 rows (Sunday first), the last column ends on `endDate`
 * (cells after it are `null`). Level 0 = no activity; 1–4 scale against the busiest day.
 */
export function buildHeatmap(
    daily: ReadonlyArray<{date: string; messages: number}>,
    endDate: string,
    weeks = 53,
): HeatmapCell[][] {
    const counts = new Map(daily.map(d => [d.date, d.messages]));
    const max = Math.max(0, ...counts.values());
    const endMs = Date.parse(`${endDate}T00:00:00Z`);
    const lastIndex = (weeks - 1) * 7 + new Date(endMs).getUTCDay();

    const columns: HeatmapCell[][] = [];
    for (let w = 0; w < weeks; w++) {
        const column: HeatmapCell[] = [];
        for (let d = 0; d < 7; d++) {
            const index = w * 7 + d;
            if (index > lastIndex) {
                column.push(null);
                continue;
            }
            const date = toIso(endMs - (lastIndex - index) * DAY_MS);
            const messages = counts.get(date) ?? 0;
            const level = (messages === 0 || max === 0 ? 0 : Math.min(4, Math.max(1, Math.ceil((messages / max) * 4)))) as HeatmapLevel;
            column.push({date, messages, level});
        }
        columns.push(column);
    }
    return columns;
}
```

- [ ] **Step 5: Implement** `src/lib/stats/format.ts`

```ts
const compact = new Intl.NumberFormat("en", {notation: "compact", maximumFractionDigits: 1});

export function formatCompact(n: number): string {
    return compact.format(n);
}

export function formatMs(ms: number | null): string {
    if (ms === null) return "—";
    if (ms < 1000) return `${Math.round(ms)} ms`;
    const seconds = ms / 1000;
    return `${seconds >= 10 ? Math.round(seconds) : Number(seconds.toFixed(1))} s`;
}

export function formatPercent(share: number | null): string {
    return share === null ? "—" : `${Math.round(share * 100)}%`;
}
```

- [ ] **Step 6: Implement** `src/lib/stats/chartColors.ts` (semantic tokens only — CSS variables generated by `src/lib/theme/css.ts`; no hex)

```ts
/** Recharts takes colour strings; CSS variables keep light/dark theme parity with zero hex literals. */
export const CHART = {
    grid: "var(--divider)",
    axis: "var(--foreground-500)",
    tooltipBg: "var(--content2)",
    tooltipText: "var(--foreground-800)",
    /** Categorical series order: brand, success, warning, danger, secondary. */
    series: ["var(--primary)", "var(--success)", "var(--warning)", "var(--danger)", "var(--secondary)"],
} as const;
```

- [ ] **Step 7: Run to verify GREEN**

Run: `cd webapp && npx vitest run src/lib/stats`
Expected: `Test Files  3 passed` (parse, heatmap, format), all tests passed.

If the `formatCompact` expectation differs by ICU build (e.g. `1.2K`), fix the **test** only if the actual output is an equivalent compact form, and report it.

- [ ] **Step 8: Commit**

```bash
git add webapp/src/lib/stats
git commit -m "feat(webapp): add heatmap grid, stat formatters and chart colour tokens"
```

---

### Task 14: Profile chat statistics replacing reputation (Model: Sonnet)

**Files:**
- Create: `webapp/src/app/(main)/profiles/[id]/ActivityHeatmap.tsx`
- Create: `webapp/src/app/(main)/profiles/[id]/ProfileChatStats.tsx`
- Modify: `webapp/src/app/(main)/profiles/[id]/ProfileDetailed.tsx`
- Modify: `webapp/src/app/(main)/profiles/[id]/page.tsx`

Rules: use `Surface` (level 3 `sunken` tiles inside the level-2 profile card — STYLE.md ladder), no borders, no hex, token classes only. ProfileService stays the source of truth for `displayName` — this task does not touch it.

- [ ] **Step 1: `ActivityHeatmap.tsx`**

```tsx
import {buildHeatmap, type HeatmapLevel} from "@/lib/stats/heatmap";
import type {DailyCount} from "@/lib/schemas/chat-stats";

const LEVEL_CLASS: Record<HeatmapLevel, string> = {
    0: "bg-content3",
    1: "bg-primary/25",
    2: "bg-primary/45",
    3: "bg-primary/70",
    4: "bg-primary",
};

export default function ActivityHeatmap({daily, endDate}: { daily: DailyCount[]; endDate: string }) {
    const columns = buildHeatmap(daily, endDate);

    return (
        <div className="overflow-x-auto pb-1">
            <div className="flex w-max gap-1" role="img" aria-label="Chat activity per day over the last year">
                {columns.map((column, w) => (
                    <div key={w} className="flex flex-col gap-1">
                        {column.map((cell, d) =>
                            cell ? (
                                <div
                                    key={d}
                                    title={`${cell.date}: ${cell.messages} ${cell.messages === 1 ? "message" : "messages"}`}
                                    className={`h-3 w-3 rounded-sm ${LEVEL_CLASS[cell.level]}`}
                                />
                            ) : (
                                <div key={d} className="h-3 w-3"/>
                            ),
                        )}
                    </div>
                ))}
            </div>
        </div>
    );
}
```

- [ ] **Step 2: `ProfileChatStats.tsx`** (server component, no hooks)

```tsx
import {Surface} from "@/components/ui/Surface";
import ActivityHeatmap from "./ActivityHeatmap";
import {formatCompact} from "@/lib/stats/format";
import type {MyChatStats} from "@/lib/schemas/chat-stats";

function Tile({label, value}: { label: string; value: string }) {
    return (
        <Surface level={3} variant="sunken" className="px-4 py-3">
            <div className="text-xs font-medium uppercase tracking-wide text-foreground-500">{label}</div>
            <div className="mt-1 truncate text-xl font-bold text-foreground-800" title={value}>{value}</div>
        </Surface>
    );
}

export default function ProfileChatStats({stats}: { stats: MyChatStats }) {
    const {totals} = stats;
    const endDate = new Date().toISOString().slice(0, 10);

    return (
        <div className="flex flex-col gap-4">
            <h2 className="text-lg font-semibold text-foreground-800">Chat activity</h2>
            {totals.messages === 0 && totals.topics === 0 ? (
                <p className="text-sm text-foreground-500">No chats yet. Start one from the Chat page.</p>
            ) : (
                <>
                    <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
                        <Tile label="Chats" value={formatCompact(totals.topics)}/>
                        <Tile label="Messages" value={formatCompact(totals.messages)}/>
                        <Tile label="Tokens" value={formatCompact(totals.promptTokens + totals.completionTokens)}/>
                        <Tile label="Favourite model" value={stats.favouriteModel ?? "—"}/>
                    </div>
                    <ActivityHeatmap daily={stats.daily} endDate={endDate}/>
                    <p className="text-xs text-foreground-500">
                        {totals.activeDays} active {totals.activeDays === 1 ? "day" : "days"} in the last year
                    </p>
                </>
            )}
        </div>
    );
}
```

- [ ] **Step 3: Edit `ProfileDetailed.tsx`** — add the prop and replace the reputation block.

Change the `Props` type to:

```tsx
type Props = {
  profile: Profile;
  currentUserProfile: boolean;
  session?: Session | null;
  /** Server-rendered chat statistics (own profile) or a privacy note (other users). */
  statsSlot?: React.ReactNode;
};
```
add `React` import if absent (`import type React from "react";`), destructure `statsSlot` in the function signature, and replace

```tsx
        <Separator />
        <div className="px-5 py-4 text-foreground-500 font-semibold">
          Reputation score:{" "}
          <span className="text-foreground-800">{profile.reputation}</span>
        </div>
```
with
```tsx
        <Separator />
        <div className="px-4 sm:px-5 py-4 sm:py-5">{statsSlot}</div>
```

- [ ] **Step 4: Edit `page.tsx`** — fetch stats for the own profile and pass the slot. Replace the file with:

```tsx
import {getProfileById} from "@/lib/actions/profile-actions";
import {getMyChatStats} from "@/lib/actions/stats-actions";
import {notFound} from "next/navigation";
import ProfileDetailed from "@/app/(main)/profiles/[id]/ProfileDetailed";
import ProfileChatStats from "@/app/(main)/profiles/[id]/ProfileChatStats";
import {auth} from "@/auth";

type Params = Promise<{id: string}>
export default async function Page({params}: {params: Params}) {
    const [session, {id}] = await Promise.all([auth(), params]);
    const currentUser = session?.user ?? null;
    const {data: profile, error} = await getProfileById(id);
    const currentUserProfile = currentUser?.id === id;

    if (error) {
        return (
            <div className="min-h-full px-3 sm:px-6 flex flex-col gap-3 pt-4">
                <h1>Profile details</h1>
                <p className="text-sm text-foreground-600">{error.message}</p>
            </div>
        );
    }

    if (!profile) return notFound();

    // Chats are private: /stats/me only ever returns the caller's own data, so other profiles show a note.
    let statsSlot: React.ReactNode = <p className="text-sm text-foreground-500">Chat activity is private.</p>;
    if (currentUserProfile) {
        const {data: stats, error: statsError} = await getMyChatStats();
        statsSlot = stats
            ? <ProfileChatStats stats={stats}/>
            : <p className="text-sm text-foreground-500">{statsError?.message ?? "Chat statistics are unavailable right now."}</p>;
    }

    return (
        <div className="min-h-full px-3 sm:px-6 flex flex-col gap-3 pt-4 pb-6">
            <h1>Profile details</h1>
            <ProfileDetailed
                profile={profile}
                currentUserProfile={currentUserProfile}
                session={currentUserProfile ? session : null}
                statsSlot={statsSlot}
            />
        </div>
    );
}
```
(add `import type React from "react";` at the top if the type-check complains about `React.ReactNode`.)

- [ ] **Step 5: Verify**

Run: `cd webapp && npx tsc --noEmit`  → Expected: no output.
Run: `cd webapp && npm run lint:design` → Expected: exit 0 / no findings for the new files.
Run: `cd webapp && npm run lint` → Expected: no errors in the touched files.

- [ ] **Step 6: Commit**

```bash
git add webapp/src/app/\(main\)/profiles
git commit -m "feat(webapp): show chat statistics heatmap on own profile instead of reputation"
```

---

### Task 15: Admin stats page with Recharts and model table (Model: Sonnet)

**Files:**
- Modify: `webapp/src/app/(main)/admin/AdminNav.tsx`
- Create: `webapp/src/app/(main)/admin/stats/page.tsx`
- Create: `webapp/src/app/(main)/admin/stats/DaysFilter.tsx`
- Create: `webapp/src/app/(main)/admin/stats/StatsCharts.tsx`
- Create: `webapp/src/app/(main)/admin/stats/ModelsTable.tsx`

Colours only via `CHART` (CSS variables) or Tailwind token classes. `AdminLayout` already redirects non-admins.

- [ ] **Step 1: AdminNav** — add the icon import and tab. Change the import and `tabs` to:

```tsx
import {Users, Tag, Shield, Activity} from "lucide-react";
...
const tabs = [
    {key: '/admin/users', label: 'Users', icon: Users},
    {key: '/admin/tags', label: 'Tags', icon: Tag},
    {key: '/admin/stats', label: 'Stats', icon: Activity},
];
```

- [ ] **Step 2: `DaysFilter.tsx`**

```tsx
import Link from "next/link";

const OPTIONS = [7, 30, 90] as const;

export default function DaysFilter({days}: { days: number }) {
    return (
        <div className="flex items-center gap-1" role="group" aria-label="Time range">
            {OPTIONS.map(option => (
                <Link
                    key={option}
                    href={`/admin/stats?days=${option}`}
                    aria-current={option === days ? "true" : undefined}
                    className={`rounded-lg px-3 py-1.5 text-sm font-medium transition-colors ${
                        option === days
                            ? "bg-primary text-primary-foreground"
                            : "text-foreground-600 hover:bg-content3"
                    }`}
                >
                    {option}d
                </Link>
            ))}
        </div>
    );
}
```

- [ ] **Step 3: `StatsCharts.tsx`**

```tsx
'use client';

import {
    Bar, BarChart, CartesianGrid, Cell, Legend, Line, LineChart, Pie, PieChart,
    ResponsiveContainer, Tooltip, XAxis, YAxis,
} from "recharts";
import {Surface} from "@/components/ui/Surface";
import {CHART} from "@/lib/stats/chartColors";
import {formatCompact} from "@/lib/stats/format";
import type {AdminOverview} from "@/lib/schemas/chat-stats";

const tooltipStyle = {
    backgroundColor: CHART.tooltipBg,
    border: "none",
    borderRadius: 12,
    color: CHART.tooltipText,
};

function ChartCard({title, children}: { title: string; children: React.ReactNode }) {
    return (
        <Surface className="p-4">
            <h2 className="mb-3 text-sm font-semibold text-foreground-700">{title}</h2>
            <div className="h-64">{children}</div>
        </Surface>
    );
}

const tick = {fill: CHART.axis, fontSize: 12};
const shortDate = (d: string) => d.slice(5);

export default function StatsCharts({overview}: { overview: AdminOverview }) {
    return (
        <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
            <ChartCard title="Daily active users and messages">
                <ResponsiveContainer width="100%" height="100%">
                    <LineChart data={overview.daily}>
                        <CartesianGrid stroke={CHART.grid} strokeDasharray="3 3"/>
                        <XAxis dataKey="date" tickFormatter={shortDate} tick={tick}/>
                        <YAxis allowDecimals={false} tick={tick}/>
                        <Tooltip contentStyle={tooltipStyle}/>
                        <Legend/>
                        <Line type="monotone" dataKey="activeUsers" name="Active users" stroke={CHART.series[0]} dot={false} strokeWidth={2}/>
                        <Line type="monotone" dataKey="messages" name="Messages" stroke={CHART.series[1]} dot={false} strokeWidth={2}/>
                    </LineChart>
                </ResponsiveContainer>
            </ChartCard>

            <ChartCard title="Tokens per day">
                <ResponsiveContainer width="100%" height="100%">
                    <BarChart data={overview.daily}>
                        <CartesianGrid stroke={CHART.grid} strokeDasharray="3 3"/>
                        <XAxis dataKey="date" tickFormatter={shortDate} tick={tick}/>
                        <YAxis tickFormatter={formatCompact} tick={tick}/>
                        <Tooltip contentStyle={tooltipStyle} formatter={(v) => formatCompact(Number(v))}/>
                        <Legend/>
                        <Bar dataKey="promptTokens" name="Prompt" stackId="tokens" fill={CHART.series[0]}/>
                        <Bar dataKey="completionTokens" name="Completion" stackId="tokens" fill={CHART.series[2]}/>
                    </BarChart>
                </ResponsiveContainer>
            </ChartCard>

            <ChartCard title="Model distribution (replies)">
                {overview.modelShare.length === 0 ? (
                    <p className="flex h-full items-center justify-center text-sm text-foreground-500">No data yet</p>
                ) : (
                    <ResponsiveContainer width="100%" height="100%">
                        <PieChart>
                            <Tooltip contentStyle={tooltipStyle}/>
                            <Legend/>
                            <Pie data={overview.modelShare} dataKey="messages" nameKey="modelId" innerRadius={50} outerRadius={90} stroke="none">
                                {overview.modelShare.map((m, i) => (
                                    <Cell key={m.modelId} fill={CHART.series[i % CHART.series.length]}/>
                                ))}
                            </Pie>
                        </PieChart>
                    </ResponsiveContainer>
                )}
            </ChartCard>
        </div>
    );
}
```
(Add `import type React from "react";` if `React.ReactNode` is not in scope.)

- [ ] **Step 4: `ModelsTable.tsx`** (server component)

```tsx
import {Surface} from "@/components/ui/Surface";
import {formatCompact, formatMs, formatPercent} from "@/lib/stats/format";
import type {ModelSummary} from "@/lib/schemas/chat-stats";

const HEAD = ["Model", "Replies", "Failed", "Stopped", "Latency p50 / p95", "TTFT p50 / p95", "Tokens in / out", "Thumbs up"];

export default function ModelsTable({models}: { models: ModelSummary[] }) {
    return (
        <Surface className="overflow-x-auto">
            <table className="w-full min-w-[720px] text-left text-sm">
                <thead>
                    <tr className="text-foreground-500">
                        {HEAD.map(h => <th key={h} className="px-4 py-3 font-medium">{h}</th>)}
                    </tr>
                </thead>
                <tbody>
                    {models.length === 0 ? (
                        <tr><td colSpan={HEAD.length} className="px-4 py-6 text-center text-foreground-500">No data yet</td></tr>
                    ) : models.map(m => (
                        <tr key={m.modelId} className="odd:bg-content3/40">
                            <td className="px-4 py-3 font-medium text-foreground-800">{m.modelId}</td>
                            <td className="px-4 py-3 tabular-nums">{formatCompact(m.replies)}</td>
                            <td className="px-4 py-3 tabular-nums">{formatPercent(m.failedShare)}</td>
                            <td className="px-4 py-3 tabular-nums">{formatPercent(m.stoppedShare)}</td>
                            <td className="px-4 py-3 tabular-nums">{formatMs(m.latencyP50Ms)} / {formatMs(m.latencyP95Ms)}</td>
                            <td className="px-4 py-3 tabular-nums">{formatMs(m.ttftP50Ms)} / {formatMs(m.ttftP95Ms)}</td>
                            <td className="px-4 py-3 tabular-nums">{formatCompact(m.promptTokens)} / {formatCompact(m.completionTokens)}</td>
                            <td className="px-4 py-3 tabular-nums">
                                {formatPercent(m.thumbsUpShare)}
                                <span className="ml-1 text-xs text-foreground-500">({m.up}↑ {m.down}↓)</span>
                            </td>
                        </tr>
                    ))}
                </tbody>
            </table>
        </Surface>
    );
}
```

- [ ] **Step 5: `page.tsx`**

```tsx
import {getAdminModels, getAdminOverview} from "@/lib/actions/stats-actions";
import {formatCompact} from "@/lib/stats/format";
import {Surface} from "@/components/ui/Surface";
import DaysFilter from "./DaysFilter";
import StatsCharts from "./StatsCharts";
import ModelsTable from "./ModelsTable";

type SearchParams = Promise<{days?: string}>;

export default async function AdminStatsPage({searchParams}: {searchParams: SearchParams}) {
    const {days: raw} = await searchParams;
    const parsed = Number(raw);
    const days = [7, 30, 90].includes(parsed) ? parsed : 30;

    const [overview, models] = await Promise.all([getAdminOverview(days), getAdminModels(days)]);

    if (overview.error || !overview.data) {
        return <p className="text-sm text-foreground-600">{overview.error?.message ?? "Statistics are unavailable."}</p>;
    }

    const o = overview.data;
    const totals = [
        {label: "Messages", value: formatCompact(o.totalMessages)},
        {label: "Chats created", value: formatCompact(o.totalTopics)},
        {label: "Tokens", value: formatCompact(o.totalTokens)},
    ];

    return (
        <div className="flex flex-col gap-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
                <h2 className="text-lg font-semibold text-foreground-800">Chat statistics, last {days} days</h2>
                <DaysFilter days={days}/>
            </div>
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
                {totals.map(t => (
                    <Surface key={t.label} className="px-4 py-3">
                        <div className="text-xs font-medium uppercase tracking-wide text-foreground-500">{t.label}</div>
                        <div className="mt-1 text-2xl font-bold text-foreground-800">{t.value}</div>
                    </Surface>
                ))}
            </div>
            <StatsCharts overview={o}/>
            <h2 className="text-lg font-semibold text-foreground-800">Models</h2>
            {models.data
                ? <ModelsTable models={models.data}/>
                : <p className="text-sm text-foreground-600">{models.error?.message ?? "Model statistics are unavailable."}</p>}
        </div>
    );
}
```

- [ ] **Step 6: Verify**

Run: `cd webapp && npx tsc --noEmit` → Expected: no output.
Run: `cd webapp && npm run lint:design` → Expected: no findings (no hex, no `bg-content*` + border).
Run: `cd webapp && npm run lint` → Expected: no errors in the touched files.
Run: `cd webapp && npm run build` → Expected: `Compiled successfully` and the route list contains `/admin/stats`. (Needs `webapp/.env.development` values only for runtime, not build; if the build requires env, run `npm run build:staging` or report the blocker.)

- [ ] **Step 7: Commit**

```bash
git add webapp/src/app/\(main\)/admin
git commit -m "feat(webapp): add admin chat statistics page with charts and model table"
```

---

### Task 16: "Popular models this week" sidebar widget (Model: Haiku)

**Files:**
- Create: `webapp/src/components/PopularModels.tsx`
- Modify: `webapp/src/components/RightSidebar.tsx` (2 lines; `LayoutShell.tsx` is NOT touched — Phase 2 edits it)

- [ ] **Step 1: `PopularModels.tsx`**

```tsx
'use client';

import {useEffect, useState} from "react";
import {Cpu} from "lucide-react";
import {Surface} from "@/components/ui/Surface";
import {getPublicChatStats} from "@/lib/actions/stats-actions";
import type {ModelShare} from "@/lib/schemas/chat-stats";

export default function PopularModels() {
    const [models, setModels] = useState<ModelShare[] | null>(null);
    const [failed, setFailed] = useState(false);

    useEffect(() => {
        getPublicChatStats(7).then(res => {
            if (res.data) setModels(res.data.topModels);
            else setFailed(true);
        });
    }, []);

    const max = models && models.length > 0 ? Math.max(...models.map(m => m.messages)) : 1;

    return (
        <Surface>
            <div className="flex items-center gap-2.5 px-4 pt-4 pb-3">
                <span className="flex h-7 w-7 items-center justify-center rounded-lg bg-primary/10">
                    <Cpu size={16} className="text-primary"/>
                </span>
                <h3 className="text-sm font-semibold tracking-wide text-foreground">Popular models this week</h3>
            </div>
            <div className="flex flex-col gap-3.5 px-4 pb-4">
                {failed ? (
                    <p className="py-2 text-center text-sm text-foreground-500">Could not load data</p>
                ) : models === null ? (
                    Array.from({length: 3}).map((_, i) => (
                        <div key={i} className="h-8 animate-pulse rounded-lg bg-content3"/>
                    ))
                ) : models.length === 0 ? (
                    <p className="py-2 text-center text-sm text-foreground-500">No data yet</p>
                ) : (
                    models.map(m => (
                        <div key={m.modelId}>
                            <div className="mb-1.5 flex items-center justify-between gap-2">
                                <span className="truncate text-sm font-semibold text-foreground-600" title={m.modelId}>{m.modelId}</span>
                                <span className="shrink-0 text-xs font-semibold tabular-nums text-foreground-500">
                                    {m.messages.toLocaleString()}
                                </span>
                            </div>
                            <div className="h-2 w-full overflow-hidden rounded-full bg-content3 shadow-inset-sm">
                                <div className="h-full rounded-full bg-primary/70" style={{width: `${(m.messages / max) * 100}%`}}/>
                            </div>
                        </div>
                    ))
                )}
            </div>
        </Surface>
    );
}
```

- [ ] **Step 2: Edit `RightSidebar.tsx`** — add `import PopularModels from "@/components/PopularModels";` after the `TopUsers` import and render it first in the column:

```tsx
            <div className='flex flex-col gap-5'>
                <PopularModels/>
                <TrendingTags/>
                <TopUsers/>
                <SupportMeButton variant="prominent" />
            </div>
```

> Note for Phase 4: after Q&A removal, `RightSidebar` should drop `TrendingTags`/`TopUsers` and its `pathname` visibility rule (currently `/questions*`, `/tags*`, `/profiles`) must be re-decided (the chat layout has no right sidebar by spec §5.1). This phase deliberately leaves both alone.

- [ ] **Step 3: Verify**

Run: `cd webapp && npx tsc --noEmit` → Expected: no output.
Run: `cd webapp && npm run lint:design` → Expected: no findings.
Run: `cd webapp && npm run lint` → Expected: no errors in the touched files.

- [ ] **Step 4: Commit**

```bash
git add webapp/src/components/PopularModels.tsx webapp/src/components/RightSidebar.tsx
git commit -m "feat(webapp): add popular models sidebar widget"
```

---

### Task 17: Full verification and handoff (Model: Haiku)

- [ ] **Step 1: Backend**

Run: `dotnet build Overflow.slnx --configuration Release` → Expected: `Build succeeded.`
Run: `dotnet test Overflow.slnx --no-build --configuration Release` → Expected: `Failed: 0` for every project. Paste per-project totals; state the number of Docker-gated tests that were **skipped** (if any) as an environment blocker, not a pass.

- [ ] **Step 2: Webapp**

Run: `cd webapp && npm test` → Expected: all Vitest suites pass (existing theme/Surface/lint-design suites + the 9+ new stats tests).
Run: `cd webapp && npx tsc --noEmit && npm run lint && npm run lint:design` → Expected: exit 0.
Run: `cd webapp && npm run build` → Expected: `Compiled successfully`.

- [ ] **Step 3: Manual verification (optional, requires the full Aspire stack + Ollama + Phase 1 ChatService)** — `cd Overflow.AppHost && dotnet run`, `cd webapp && npm run dev`:
  1. Send a few chat messages (Phase 2 UI, or `POST /chats/topics/{id}/messages` against the gateway) and rate one reply.
  2. `GET :8001/stats/chat/public` → non-zero `messages`.
  3. Signed in: open your own `/profiles/{id}` → tiles, heatmap and favourite model render; another user's profile shows "Chat activity is private".
  4. As an `admin` realm role: `/admin/stats` shows the Stats tab, three charts, and the models table with p50/p95; switch 7d/30d/90d.
  5. Verify light and dark themes (charts and heatmap use tokens).
  6. Open a page with the right sidebar (`/profiles`) → "Popular models this week" renders.
  If not run, report "manual verification not performed" explicitly.

- [ ] **Step 4: Update roadmap status** — in `docs/superpowers/plans/2026-12-09-chat-rework-roadmap.md` set the Phase 3 row's Plan cell to `[2026-12-09-phase-3-chat-stats.md](2026-12-09-phase-3-chat-stats.md)` and Status to `Ready`.

- [ ] **Step 5: Commit**

```bash
git add docs/superpowers/plans/2026-12-09-chat-rework-roadmap.md
git commit -m "docs: mark phase 3 plan ready in roadmap"
```

---

## Phase 3 done when

- [ ] `dotnet build Overflow.slnx -c Release` and `dotnet test Overflow.slnx -c Release` pass; skipped Docker-gated tests (if any) are explicitly reported.
- [ ] `ChatMessageCompleted/TopicCreated/TopicDeleted/Rated` are consumed into four chat document types; rating changes apply −previous/+current; histogram p50/p95 are unit-tested; 20 concurrent intake events lose no updates (Docker test).
- [ ] `/stats/chat/public` anonymous + cached 5 min, `/stats/me` signed-in only, `/stats/admin/overview|models` admin-only (attribute test + runtime 401 check if the stack ran); Q&A `/stats/trending-tags|top-users` still anonymous.
- [ ] StatsService validates Keycloak JWTs (`ConfigureKeycloakFromSettings`, `AddKeyCloakAuthentication`, `UseAuthentication/UseAuthorization`); AppHost `stat-svc` references/waits for Keycloak; k8s/ingress/YARP verified to need no change.
- [ ] `UserDeleted` removes the user's `UserDailyChatStats` + `DailyActiveUser` and archives their stream; model/global aggregates remain.
- [ ] Webapp: own-profile totals tiles + heatmap + favourite model replace the reputation display; `/admin/stats` (new AdminNav tab) with Recharts + per-model table; "Popular models this week" widget in `RightSidebar`; `npm test`, `tsc`, `lint`, `lint:design`, `npm run build` pass; no hex colours; `LayoutShell.tsx` untouched.
- [ ] Left for Phase 4 (do not do here): remove Q&A stats code (`TrendingTagsProjection`, `TopUsersProjection`, `TagDailyUsage`, `UserDailyReputation`, `StatsController` Q&A actions, `TopUsers.tsx`, `TrendingTags.tsx`, `getTopUsers`), `Profile.reputation` field, re-decide `RightSidebar` visibility, update `CLAUDE.md` ("Search/Stats skip auth" is now false for StatsService) and docs.

## Self-review (spec coverage)

| Spec requirement | Task |
|---|---|
| §4.1 intake into Marten streams (stream id = userId) | 6 |
| §4.1 `UserDailyChatStats`, `ModelDailyStats` (+ histograms, latency/TTFT sums), `DailyActiveUser`, `GlobalDailyStats` | 2, 4, 5 |
| §4.1 rating `−previous / +current` | 4 (unit), 5 (integration) |
| §4.2 `/stats/chat/public` (FusionCache 5 min), `/stats/me`, `/stats/admin/overview`, `/stats/admin/models`, admin role | 8, 9 |
| §4.2 percentiles from histogram buckets | 3, 8 |
| §4.2 Keycloak auth on StatsService | 9, 10 |
| §4.3 user deletion cleanup | 7 |
| §5.5 profile totals + heatmap + favourite model | 13, 14 |
| §5.5 `/admin/stats` + AdminNav tab + Recharts with semantic tokens | 12, 13, 15 |
| §5.5 "Popular models this week" widget | 16 |
| §8 unit tests (projections incl. rating ±, histogram → p50/p95; FakeLogger) + Docker-gated integration | 3, 4, 5–9 |
| §9 risks | duplicate delivery (A10), concurrency (A9), cache staleness (A6) |
| YARP/ingress `/stats` auth check | 10 |

Type-consistency check: `ModelSummary`/`AdminOverview`/`MyChatStats`/`PublicChatStats` fields (camelCased by ASP.NET) match the zod schemas in Task 12; `ChatStatsApplier.Apply` overloads, `ChatStatsIds.*`, `LatencyHistogram.{BucketFor,Merge,Percentile,Empty}`, `DaysWindow.{Clamp,Range}`, `StatsWriteGate.AcquireAsync`, `ChatEventsHandler.Handle` and the four query handler constructors are defined before use in later tasks.
