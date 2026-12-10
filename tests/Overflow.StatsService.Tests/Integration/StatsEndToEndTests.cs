using System.Net;
using System.Text.Json;
using Overflow.Contracts;
using Overflow.StatsService.Tests.Infrastructure;
using static Overflow.StatsService.Tests.Infrastructure.StatsScenario;

namespace Overflow.StatsService.Tests.Integration;

/// <summary>
/// Drives the real StatsService through RabbitMQ and asserts the HTTP responses the webapp consumes, with numbers
/// computed by hand from <see cref="StatsScenario"/>. Also writes each response as a webapp contract fixture.
/// </summary>
[Collection(StatsApiCollection.Name)]
public class StatsEndToEndTests(StatsApiFixture fx) : IAsyncLifetime
{
    public Task InitializeAsync() => DockerAvailability.IsAvailable ? fx.ResetAsync() : Task.CompletedTask;

    public async Task DisposeAsync()
    {
        if (DockerAvailability.IsAvailable)
        {
            Assert.Equal(0L, await fx.DeadLetterCountAsync());
        }
    }

    private async Task SeedScenarioAsync()
    {
        await fx.PublishAsync(Build().ToArray());
        await fx.WaitForEventsAsync(EventCount);
    }

    private static void AssertDouble(double expected, JsonElement actual) => Assert.Equal(expected, actual.GetDouble(), 9);

    // ─── pipeline ───────────────────────────────────────────────────────

    [DockerFact]
    public async Task Pipeline_StoresEveryEventType_InMartenEvents_AndNothingIsDeadLettered()
    {
        await SeedScenarioAsync();

        var types = await fx.EventTypeCountsAsync();
        Assert.Equal(4, types["chat_topic_created"]);
        Assert.Equal(1, types["chat_topic_deleted"]);
        Assert.Equal(11, types["chat_message_completed"]);
        Assert.Equal(8, types["chat_message_rated"]);
        Assert.Equal(4, types.Count);
        Assert.Equal(0L, await fx.DeadLetterCountAsync());
    }

    // ─── public ─────────────────────────────────────────────────────────

    [DockerFact]
    public async Task Public_7Days_ExcludesDataOlderThanWindow()
    {
        await SeedScenarioAsync();
        var raw = await StatsApiFixture.GetRawAsync(fx.Anonymous(), "/stats/chat/public?days=7");
        StatsApiFixture.WriteWebappFixture("stats-public.json", raw);
        var j = StatsApiFixture.Parse(raw);

        Assert.Equal(7, j.GetProperty("days").GetInt32());
        // topics created in 12-30..01-05: alice 2 (D0) + bob 1 (D1); carol's D8 topic is outside. Deletion does not subtract.
        Assert.Equal(3, j.GetProperty("chats").GetInt32());
        // visible replies D0 (alice 2, carol 1) + D1 (alice 2, bob 1) + D2 (bob 1) = 7
        Assert.Equal(7, j.GetProperty("messages").GetInt32());
        var top = j.GetProperty("topModels").EnumerateArray().ToList();
        Assert.Equal(2, top.Count);
        // A: completed #1,#2,#7 + stopped #4,#5 = 5 ; B: completed #3,#8,#10 = 3
        Assert.Equal(A, top[0].GetProperty("modelId").GetString());
        Assert.Equal(4, top[0].GetProperty("messages").GetInt32());  // A visible replies; the empty Stopped no longer counts
        Assert.Equal(B, top[1].GetProperty("modelId").GetString());
        Assert.Equal(3, top[1].GetProperty("messages").GetInt32());
    }

    [DockerFact]
    public async Task Public_Windows_1Day_30Days_AndClamping()
    {
        await SeedScenarioAsync();
        var c = fx.Anonymous();

        var one = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(c, "/stats/chat/public?days=1"));
        Assert.Equal(1, one.GetProperty("days").GetInt32());
        Assert.Equal(2, one.GetProperty("chats").GetInt32());
        Assert.Equal(3, one.GetProperty("messages").GetInt32()); // alice #1,#2 + carol #10 (00:00:00 belongs to D0)
        Assert.Equal(2, one.GetProperty("topModels")[0].GetProperty("messages").GetInt32()); // A visible: #1,#2 (the empty stop is excluded)
        Assert.Equal(1, one.GetProperty("topModels")[1].GetProperty("messages").GetInt32()); // B: #10

        await fx.ClearCacheAsync();
        var thirty = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(c, "/stats/chat/public?days=30"));
        Assert.Equal(4, thirty.GetProperty("chats").GetInt32());
        Assert.Equal(8, thirty.GetProperty("messages").GetInt32());
        Assert.Equal(5, thirty.GetProperty("topModels")[0].GetProperty("messages").GetInt32()); // A: 5 + bob D8 #9  // A visible: 4 + bob D8 #9 (empty stop excluded)
        Assert.Equal(3, thirty.GetProperty("topModels")[1].GetProperty("messages").GetInt32());

        await fx.ClearCacheAsync();
        var clamped = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(c, "/stats/chat/public?days=999"));
        Assert.Equal(30, clamped.GetProperty("days").GetInt32());
        await fx.ClearCacheAsync();
        var dflt = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(c, "/stats/chat/public"));
        Assert.Equal(7, dflt.GetProperty("days").GetInt32());
        await fx.ClearCacheAsync();
        var neg = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(c, "/stats/chat/public?days=-3"));
        Assert.Equal(7, neg.GetProperty("days").GetInt32());
    }

    [DockerFact]
    public async Task Public_Empty_IsZerosAndEmptyList()
    {
        var raw = await StatsApiFixture.GetRawAsync(fx.Anonymous(), "/stats/chat/public?days=7");
        StatsApiFixture.WriteWebappFixture("stats-public-empty.json", raw);
        var j = StatsApiFixture.Parse(raw);
        Assert.Equal(0, j.GetProperty("chats").GetInt32());
        Assert.Equal(0, j.GetProperty("messages").GetInt32());
        Assert.Equal(0, j.GetProperty("topModels").GetArrayLength());
    }

    [DockerFact]
    public async Task Public_IsCached_UntilCacheIsCleared()
    {
        var c = fx.Anonymous();
        await fx.PublishAsync(Msg("alice", A, ChatMessageStatus.Completed, 1, 1, 100, 50, D0.AddHours(9)));
        await fx.WaitForEventsAsync(1);
        var first = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(c, "/stats/chat/public?days=7"));
        Assert.Equal(1, first.GetProperty("messages").GetInt32());

        await fx.PublishAsync(Msg("alice", A, ChatMessageStatus.Completed, 1, 1, 100, 50, D0.AddHours(10)));
        await fx.WaitForEventsAsync(2);

        // within the 5-minute FusionCache TTL the response is served from cache (stale by design)
        var cached = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(c, "/stats/chat/public?days=7"));
        Assert.Equal(1, cached.GetProperty("messages").GetInt32());
        // a different window is a different cache key
        var other = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(c, "/stats/chat/public?days=30"));
        Assert.Equal(2, other.GetProperty("messages").GetInt32());

        await fx.ClearCacheAsync();
        var fresh = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(c, "/stats/chat/public?days=7"));
        Assert.Equal(2, fresh.GetProperty("messages").GetInt32());
    }

    // ─── me ─────────────────────────────────────────────────────────────

    [DockerFact]
    public async Task Me_Alice_TotalsFavouriteAndHeatmapSeries()
    {
        await SeedScenarioAsync();
        var raw = await StatsApiFixture.GetRawAsync(fx.As("alice"), "/stats/me");
        StatsApiFixture.WriteWebappFixture("stats-me.json", raw);
        var j = StatsApiFixture.Parse(raw);

        Assert.Equal(365, j.GetProperty("days").GetInt32());
        var t = j.GetProperty("totals");
        Assert.Equal(2, t.GetProperty("topics").GetInt32());           // 2 created; deletion does not subtract
        Assert.Equal(4, t.GetProperty("messages").GetInt32());         // #1,#2 (D0) + #3,#4 (D1); #5 empty stop and #6 failure excluded
        Assert.Equal(177, t.GetProperty("promptTokens").GetInt64());   // 100+50+10+5+4+8
        Assert.Equal(327, t.GetProperty("completionTokens").GetInt64());// 200+100+20+7
        Assert.Equal(2, t.GetProperty("activeDays").GetInt32());
        Assert.Equal(A, j.GetProperty("favouriteModel").GetString()); // A 3 (#1,#2,#4) vs B 1
        var daily = j.GetProperty("daily").EnumerateArray().ToList();
        Assert.Equal(2, daily.Count);
        Assert.Equal("2031-01-04", daily[0].GetProperty("date").GetString()); // sorted ascending, ISO date
        Assert.Equal(2, daily[0].GetProperty("messages").GetInt32());
        Assert.Equal("2031-01-05", daily[1].GetProperty("date").GetString());
        Assert.Equal(2, daily[1].GetProperty("messages").GetInt32());
    }

    [DockerFact]
    public async Task Me_UsersAreIsolated_AndWindowIsHonoured()
    {
        await SeedScenarioAsync();

        var bob = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.As("bob"), "/stats/me?days=365"));
        var bt = bob.GetProperty("totals");
        Assert.Equal(1, bt.GetProperty("topics").GetInt32());
        Assert.Equal(3, bt.GetProperty("messages").GetInt32());
        Assert.Equal(51, bt.GetProperty("promptTokens").GetInt64());
        Assert.Equal(72, bt.GetProperty("completionTokens").GetInt64());
        Assert.Equal(3, bt.GetProperty("activeDays").GetInt32());
        Assert.Equal(A, bob.GetProperty("favouriteModel").GetString());
        Assert.Equal(["2030-12-28", "2031-01-03", "2031-01-04"],
            bob.GetProperty("daily").EnumerateArray().Select(d => d.GetProperty("date").GetString()!).ToArray());

        // 3-day window 01-03..01-05 drops bob's D8 reply: A 1 vs B 1 -> tie broken by ordinal id
        var bob3 = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.As("bob"), "/stats/me?days=3"));
        Assert.Equal(3, bob3.GetProperty("days").GetInt32());
        Assert.Equal(2, bob3.GetProperty("totals").GetProperty("messages").GetInt32());
        Assert.Equal(50, bob3.GetProperty("totals").GetProperty("promptTokens").GetInt64());
        Assert.Equal(70, bob3.GetProperty("totals").GetProperty("completionTokens").GetInt64());
        Assert.Equal(A, bob3.GetProperty("favouriteModel").GetString());

        // carol: a failed reply and a topic-only day contribute tokens/topics but never messages or active days
        var carol = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.As("carol"), "/stats/me"));
        var ct = carol.GetProperty("totals");
        Assert.Equal(1, ct.GetProperty("topics").GetInt32());
        Assert.Equal(1, ct.GetProperty("messages").GetInt32());
        Assert.Equal(24, ct.GetProperty("promptTokens").GetInt64());
        Assert.Equal(25, ct.GetProperty("completionTokens").GetInt64());
        Assert.Equal(1, ct.GetProperty("activeDays").GetInt32());
        Assert.Equal(B, carol.GetProperty("favouriteModel").GetString());
        Assert.Equal(1, carol.GetProperty("daily").GetArrayLength());
    }

    [DockerFact]
    public async Task Me_UserWithoutData_IsZeroWithNullFavouriteAndEmptyDaily()
    {
        await SeedScenarioAsync();
        var raw = await StatsApiFixture.GetRawAsync(fx.As("nobody"), "/stats/me");
        StatsApiFixture.WriteWebappFixture("stats-me-empty.json", raw);
        var j = StatsApiFixture.Parse(raw);
        Assert.Equal(JsonValueKind.Null, j.GetProperty("favouriteModel").ValueKind);
        Assert.Equal(0, j.GetProperty("daily").GetArrayLength());
        var t = j.GetProperty("totals");
        Assert.Equal(0, t.GetProperty("topics").GetInt32());
        Assert.Equal(0, t.GetProperty("messages").GetInt32());
        Assert.Equal(0, t.GetProperty("activeDays").GetInt32());
    }

    [DockerFact]
    public async Task Me_RegenerateAndFirstExchangeFlags_CountAsOrdinaryReplies()
    {
        await fx.PublishAsync(
            Msg("zed", A, ChatMessageStatus.Completed, 10, 10, 100, 10, D0.AddHours(1), firstExchange: true),
            Msg("zed", A, ChatMessageStatus.Completed, 10, 10, 100, 10, D0.AddHours(2), regenerate: true));
        await fx.WaitForEventsAsync(2);
        var j = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.As("zed"), "/stats/me"));
        Assert.Equal(2, j.GetProperty("totals").GetProperty("messages").GetInt32());
        Assert.Equal(20, j.GetProperty("totals").GetProperty("completionTokens").GetInt64());
    }

    [DockerFact]
    public async Task UtcDayBoundary_SplitsAtMidnightUtc()
    {
        await fx.PublishAsync(
            Msg("zed", A, ChatMessageStatus.Completed, 1, 1, 100, 10, new DateTime(2031, 1, 4, 23, 59, 59, 999, DateTimeKind.Utc)),
            Msg("zed", A, ChatMessageStatus.Completed, 1, 1, 100, 10, new DateTime(2031, 1, 5, 0, 0, 0, DateTimeKind.Utc)));
        await fx.WaitForEventsAsync(2);
        var j = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.As("zed"), "/stats/me"));
        var daily = j.GetProperty("daily").EnumerateArray().ToList();
        Assert.Equal(["2031-01-04", "2031-01-05"], daily.Select(d => d.GetProperty("date").GetString()!).ToArray());
        Assert.All(daily, d => Assert.Equal(1, d.GetProperty("messages").GetInt32()));
    }

    // ─── admin overview ─────────────────────────────────────────────────

    [DockerFact]
    public async Task AdminOverview_30Days_DailySeriesTotalsAndModelShare()
    {
        await SeedScenarioAsync();
        var raw = await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/overview");
        StatsApiFixture.WriteWebappFixture("stats-admin-overview.json", raw);
        var j = StatsApiFixture.Parse(raw);

        Assert.Equal(30, j.GetProperty("days").GetInt32());
        var daily = j.GetProperty("daily").EnumerateArray().ToList();
        Assert.Equal(30, daily.Count); // zero-filled
        Assert.Equal("2030-12-07", daily[0].GetProperty("date").GetString());
        Assert.Equal("2031-01-05", daily[^1].GetProperty("date").GetString());

        JsonElement Day(string date) => daily.Single(d => d.GetProperty("date").GetString() == date);
        void AssertDay(string date, int dau, int messages, int topics, long prompt, long completion)
        {
            var d = Day(date);
            Assert.Equal(dau, d.GetProperty("activeUsers").GetInt32());
            Assert.Equal(messages, d.GetProperty("messages").GetInt32());
            Assert.Equal(topics, d.GetProperty("topicsCreated").GetInt32());
            Assert.Equal(prompt, d.GetProperty("promptTokens").GetInt64());
            Assert.Equal(completion, d.GetProperty("completionTokens").GetInt64());
        }

        AssertDay("2031-01-05", 2, 3, 2, 177, 325); // DAU alice+carol
        AssertDay("2031-01-04", 2, 3, 1, 45, 67);   // DAU alice+bob
        AssertDay("2031-01-03", 2, 1, 0, 29, 30);   // DAU bob+carol (carol's failed reply still marks her active)
        AssertDay("2030-12-28", 1, 1, 1, 1, 2);     // DAU bob; carol's topic only
        AssertDay("2031-01-02", 0, 0, 0, 0, 0);
        Assert.Equal(8, j.GetProperty("totalMessages").GetInt32());
        Assert.Equal(4, j.GetProperty("totalTopics").GetInt32());
        Assert.Equal(676, j.GetProperty("totalTokens").GetInt64());

        var share = j.GetProperty("modelShare").EnumerateArray().ToList();
        Assert.Equal(2, share.Count);
        Assert.Equal(A, share[0].GetProperty("modelId").GetString());
        Assert.Equal(5, share[0].GetProperty("messages").GetInt32());  // visible replies, consistent with totalMessages (5 + 3 = 8)
        Assert.Equal(B, share[1].GetProperty("modelId").GetString());
        Assert.Equal(3, share[1].GetProperty("messages").GetInt32());
    }

    [DockerFact]
    public async Task AdminOverview_Empty_IsZeroFilled()
    {
        var raw = await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/overview?days=7");
        StatsApiFixture.WriteWebappFixture("stats-admin-overview-empty.json", raw);
        var j = StatsApiFixture.Parse(raw);
        Assert.Equal(7, j.GetProperty("daily").GetArrayLength());
        Assert.Equal(0, j.GetProperty("totalMessages").GetInt32());
        Assert.Equal(0, j.GetProperty("modelShare").GetArrayLength());
    }

    // ─── admin models ───────────────────────────────────────────────────

    [DockerFact]
    public async Task AdminModels_30Days_CountsTokensPercentilesAndRatings()
    {
        await SeedScenarioAsync();
        var raw = await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/models");
        StatsApiFixture.WriteWebappFixture("stats-admin-models.json", raw);
        var models = StatsApiFixture.Parse(raw).EnumerateArray().ToList();
        Assert.Equal(2, models.Count);

        var a = models[0];
        Assert.Equal(A, a.GetProperty("modelId").GetString());
        Assert.Equal(5, a.GetProperty("replies").GetInt32());  // visible replies (empty stop excluded)
        Assert.Equal(4, a.GetProperty("completed").GetInt32());
        Assert.Equal(2, a.GetProperty("stopped").GetInt32());
        Assert.Equal(1, a.GetProperty("failed").GetInt32());
        AssertDouble(1.0 / 7, a.GetProperty("failedShare"));
        AssertDouble(2.0 / 7, a.GetProperty("stoppedShare"));
        Assert.Equal(199, a.GetProperty("promptTokens").GetInt64());
        Assert.Equal(349, a.GetProperty("completionTokens").GetInt64());
        // latency samples 600/700 -> (500,1000], 1800 -> (1000,2000], 3000 -> (2000,4000]
        AssertDouble(1000, a.GetProperty("latencyP50Ms"));
        AssertDouble(4000, a.GetProperty("latencyP95Ms"));
        // ttft samples 100/200 -> (0,250], 400 -> (250,500], 1500 -> (1000,2000]
        AssertDouble(250, a.GetProperty("ttftP50Ms"));
        AssertDouble(2000, a.GetProperty("ttftP95Ms"));
        Assert.Equal(3, a.GetProperty("up").GetInt32());
        Assert.Equal(1, a.GetProperty("down").GetInt32());
        AssertDouble(0.75, a.GetProperty("thumbsUpShare"));

        var b = models[1];
        Assert.Equal(B, b.GetProperty("modelId").GetString());
        Assert.Equal(3, b.GetProperty("replies").GetInt32());
        Assert.Equal(3, b.GetProperty("completed").GetInt32());
        Assert.Equal(0, b.GetProperty("stopped").GetInt32());
        Assert.Equal(1, b.GetProperty("failed").GetInt32());
        AssertDouble(0.25, b.GetProperty("failedShare"));
        AssertDouble(0, b.GetProperty("stoppedShare"));
        Assert.Equal(53, b.GetProperty("promptTokens").GetInt64());
        Assert.Equal(75, b.GetProperty("completionTokens").GetInt64());
        // latency 100 -> b0, 500 -> (250,500], 12000 -> (8000,15000]
        AssertDouble(500, b.GetProperty("latencyP50Ms"));
        AssertDouble(15000, b.GetProperty("latencyP95Ms"));
        // ttft 250 -> (0,250], 3000 -> (2000,4000]; the null TTFT is excluded
        AssertDouble(250, b.GetProperty("ttftP50Ms"));
        AssertDouble(4000, b.GetProperty("ttftP95Ms"));
        Assert.Equal(0, b.GetProperty("up").GetInt32());   // carol's up was un-rated
        Assert.Equal(1, b.GetProperty("down").GetInt32());
        AssertDouble(0, b.GetProperty("thumbsUpShare"));
    }

    [DockerFact]
    public async Task AdminModels_3DayWindow_ExcludesOlderReplies()
    {
        await SeedScenarioAsync();
        var models = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/models?days=3")).EnumerateArray().ToList();
        var a = models.Single(m => m.GetProperty("modelId").GetString() == A);
        Assert.Equal(3, a.GetProperty("completed").GetInt32()); // bob's D8 reply dropped
        Assert.Equal(2, a.GetProperty("stopped").GetInt32());
        Assert.Equal(1, a.GetProperty("failed").GetInt32());
        Assert.Equal(198, a.GetProperty("promptTokens").GetInt64());
        Assert.Equal(347, a.GetProperty("completionTokens").GetInt64());
        AssertDouble(2000, a.GetProperty("latencyP50Ms")); // samples 600,1800,3000
        AssertDouble(4000, a.GetProperty("latencyP95Ms"));
    }

    [DockerFact]
    public async Task AdminModels_Empty_IsEmptyArray()
    {
        var raw = await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/models");
        StatsApiFixture.WriteWebappFixture("stats-admin-models-empty.json", raw);
        Assert.Equal(0, StatsApiFixture.Parse(raw).GetArrayLength());
    }

    [DockerFact]
    public async Task AdminModels_ModelWithOnlyFailures_HasNullLatencyAndNullThumbs()
    {
        await fx.PublishAsync(Msg("zed", B, ChatMessageStatus.Failed, 5, 0, 10, null, D0.AddHours(1)));
        await fx.WaitForEventsAsync(1);
        var m = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/models"))[0];
        Assert.Equal(0, m.GetProperty("replies").GetInt32());
        AssertDouble(1, m.GetProperty("failedShare"));
        Assert.Equal(JsonValueKind.Null, m.GetProperty("latencyP50Ms").ValueKind);
        Assert.Equal(JsonValueKind.Null, m.GetProperty("ttftP95Ms").ValueKind);
        Assert.Equal(JsonValueKind.Null, m.GetProperty("thumbsUpShare").ValueKind);
    }

    [DockerFact]
    public async Task Ratings_ReRateUpToDown_AndCrossDayUnrate_NetOutAndNeverGoNegative()
    {
        await fx.PublishAsync(
            Rate("u1", A, null, ChatRating.Up, D0.AddHours(1)),
            Rate("u1", A, ChatRating.Up, ChatRating.Down, D0.AddHours(2)));          // net: up 0, down 1
        await fx.PublishAsync(Rate("u2", B, null, ChatRating.Up, D1.AddHours(1)));  // B: +1 up on D1
        await fx.PublishAsync(Rate("u2", B, ChatRating.Up, null, D0.AddHours(1)));  // B: -1 up on D0
        await fx.WaitForEventsAsync(4);

        var all = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/models?days=30")).EnumerateArray().ToList();
        var a = all.Single(m => m.GetProperty("modelId").GetString() == A);
        Assert.Equal(0, a.GetProperty("up").GetInt32());
        Assert.Equal(1, a.GetProperty("down").GetInt32());
        AssertDouble(0, a.GetProperty("thumbsUpShare"));
        var b = all.Single(m => m.GetProperty("modelId").GetString() == B);
        Assert.Equal(0, b.GetProperty("up").GetInt32()); // +1 (D1) -1 (D0) = 0

        // window = D0 only: B's day net is -1, which is clamped to 0 rather than shown negative
        var d0 = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/models?days=1")).EnumerateArray().ToList();
        Assert.Equal(0, d0.Single(m => m.GetProperty("modelId").GetString() == B).GetProperty("up").GetInt32());
    }

    // ─── auth ───────────────────────────────────────────────────────────

    [DockerFact]
    public async Task Authorization_AnonymousAndNonAdmin()
    {
        Assert.Equal(HttpStatusCode.OK, (await fx.Anonymous().GetAsync("/stats/chat/public")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fx.Anonymous().GetAsync("/stats/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fx.Anonymous().GetAsync("/stats/admin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fx.Anonymous().GetAsync("/stats/admin/models")).StatusCode);

        var user = fx.As("alice");
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("/stats/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/stats/admin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/stats/admin/models")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await fx.Admin().GetAsync("/stats/admin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fx.Admin().GetAsync("/stats/admin/models")).StatusCode);
    }

    // ─── deletion ───────────────────────────────────────────────────────

    [DockerFact]
    public async Task UserDeleted_RemovesPersonalStats_KeepsAggregates_AndArchivesStream()
    {
        await SeedScenarioAsync();
        await fx.PublishAsync(new UserDeleted("alice"));
        await StatsApiFixture.WaitUntilAsync(async () =>
            (await fx.As("alice").GetStringAsync("/stats/me")).Contains("\"messages\":0"), "alice's personal stats removed");

        var me = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.As("alice"), "/stats/me"));
        Assert.Equal(0, me.GetProperty("totals").GetProperty("messages").GetInt32());
        Assert.Equal(JsonValueKind.Null, me.GetProperty("favouriteModel").ValueKind);
        Assert.Equal(0, me.GetProperty("daily").GetArrayLength());

        // bob is untouched
        Assert.Equal(3, StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.As("bob"), "/stats/me")).GetProperty("totals").GetProperty("messages").GetInt32());

        var ov = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/overview"));
        var daily = ov.GetProperty("daily").EnumerateArray().ToList();
        Assert.Equal(8, ov.GetProperty("totalMessages").GetInt32());     // aggregates keep alice's messages
        Assert.Equal(676, ov.GetProperty("totalTokens").GetInt64());
        Assert.Equal(1, daily.Single(d => d.GetProperty("date").GetString() == "2031-01-05").GetProperty("activeUsers").GetInt32()); // carol only
        Assert.Equal(1, daily.Single(d => d.GetProperty("date").GetString() == "2031-01-04").GetProperty("activeUsers").GetInt32()); // bob only

        var models = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/models")).EnumerateArray().ToList();
        Assert.Equal(4, models[0].GetProperty("completed").GetInt32());

        await using var conn = new Npgsql.NpgsqlConnection(fx.PostgresConnectionString);
        await conn.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand("select count(*) from mt_events where stream_id = 'alice' and is_archived", conn);
        Assert.Equal(11L, (long)(await cmd.ExecuteScalarAsync())!); // 2 topics + 1 deletion + 6 replies + 2 ratings
    }

    [DockerFact]
    public async Task UserDeleted_ForUnknownUser_AndRepeatedDelivery_IsHarmless()
    {
        await fx.PublishAsync(Msg("bob", A, ChatMessageStatus.Completed, 3, 4, 100, 10, D0.AddHours(1)));
        await fx.WaitForEventsAsync(1);

        // a user who never chatted (no stream), then the same user twice, then bob's own message again afterwards
        await fx.PublishAsync(new UserDeleted("never-chatted"), new UserDeleted("alice"), new UserDeleted("alice"));
        await Task.Delay(TimeSpan.FromSeconds(3));
        await fx.PublishAsync(Msg("bob", A, ChatMessageStatus.Completed, 3, 4, 100, 10, D0.AddHours(2)));
        await fx.WaitForEventsAsync(2);

        Assert.Equal(2, StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.As("bob"), "/stats/me")).GetProperty("totals").GetProperty("messages").GetInt32());
        Assert.Equal(0L, await fx.DeadLetterCountAsync());
    }

    // ─── concurrency ────────────────────────────────────────────────────

    [DockerFact]
    public async Task ConcurrentDelivery_Of200Events_ProducesExactSums()
    {
        var users = new[] { "u1", "u2", "u3", "u4" };
        var events = Enumerable.Range(0, 200)
            .Select(i => (object)Msg(users[i % 4], A, ChatMessageStatus.Completed, 3, 5, 1000, 100, D0.AddMinutes(i)))
            .Concat(Enumerable.Range(0, 20).Select(i => (object)Topic(users[i % 4], A, D0.AddMinutes(i))))
            .Concat(Enumerable.Range(0, 20).Select(i => (object)Rate(users[i % 4], A, null, i % 2 == 0 ? ChatRating.Up : ChatRating.Down, D0.AddMinutes(i))))
            .ToList();
        await fx.PublishConcurrentlyAsync(events);
        await fx.WaitForEventsAsync(240, 120);
        Assert.Equal(240, await fx.EventCountAsync());

        var ov = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/overview?days=1"));
        var day = ov.GetProperty("daily")[0];
        Assert.Equal(4, day.GetProperty("activeUsers").GetInt32());
        Assert.Equal(200, day.GetProperty("messages").GetInt32());
        Assert.Equal(20, day.GetProperty("topicsCreated").GetInt32());
        Assert.Equal(600, day.GetProperty("promptTokens").GetInt64());
        Assert.Equal(1000, day.GetProperty("completionTokens").GetInt64());

        var m = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/models?days=1"))[0];
        Assert.Equal(200, m.GetProperty("completed").GetInt32());
        Assert.Equal(10, m.GetProperty("up").GetInt32());
        Assert.Equal(10, m.GetProperty("down").GetInt32());
        AssertDouble(0.5, m.GetProperty("thumbsUpShare"));
        AssertDouble(750, m.GetProperty("latencyP50Ms")); // all 200 samples in (500,1000]: median rank 100/200
        AssertDouble(975, m.GetProperty("latencyP95Ms"));

        foreach (var u in users)
        {
            var me = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.As(u), "/stats/me"));
            Assert.Equal(50, me.GetProperty("totals").GetProperty("messages").GetInt32());
            Assert.Equal(5, me.GetProperty("totals").GetProperty("topics").GetInt32());
        }

        Assert.Equal(0L, await fx.DeadLetterCountAsync());
    }

    // ─── idempotent consumption (at-least-once delivery) ────────────────

    [DockerFact]
    public async Task RedeliveredMessages_AreCountedOnce_DistinctOnesAreAllCounted()
    {
        // The same wire message (same Wolverine message_id) delivered 1 + 3 times, for every event type.
        var completed = Msg("alice", A, ChatMessageStatus.Completed, 10, 20, 1000, 100, D0.AddHours(10));
        await fx.PublishWithRedeliveriesAsync(completed, extraCopies: 3);
        await fx.PublishWithRedeliveriesAsync(Topic("alice", A, D0.AddHours(9)), extraCopies: 2);
        await fx.PublishWithRedeliveriesAsync(Rate("alice", A, null, ChatRating.Up, D0.AddHours(11)), extraCopies: 2);
        await fx.PublishWithRedeliveriesAsync(new ChatTopicDeleted(Guid.NewGuid(), "alice", D0.AddHours(12)), extraCopies: 2);
        // ...plus two distinct messages that must NOT be mistaken for duplicates (identical content, different ids).
        await fx.PublishAsync(Msg("bob", A, ChatMessageStatus.Completed, 3, 5, 1000, 100, D0.AddHours(10)),
            Msg("bob", A, ChatMessageStatus.Completed, 3, 5, 1000, 100, D0.AddHours(10)));

        await fx.WaitForEventsAsync(6);
        await fx.WaitForConsumersIdleAsync();

        Assert.Equal(6, await fx.EventCountAsync()); // 4 distinct alice + 2 bob; 9 redeliveries dropped (rolled back; Marten leaves inert tombstone rows, not counted)
        Assert.Equal(6, await fx.ProcessedMessageCountAsync());

        var ov = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/overview?days=1"));
        var day = ov.GetProperty("daily")[0];
        Assert.Equal(3, day.GetProperty("messages").GetInt32());
        Assert.Equal(1, day.GetProperty("topicsCreated").GetInt32());
        Assert.Equal(16, day.GetProperty("promptTokens").GetInt64());
        Assert.Equal(30, day.GetProperty("completionTokens").GetInt64());

        var m = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.Admin(), "/stats/admin/models?days=1"))[0];
        Assert.Equal(3, m.GetProperty("completed").GetInt32());
        Assert.Equal(1, m.GetProperty("up").GetInt32());

        var me = StatsApiFixture.Parse(await StatsApiFixture.GetRawAsync(fx.As("alice"), "/stats/me"));
        Assert.Equal(1, me.GetProperty("totals").GetProperty("messages").GetInt32());
        Assert.Equal(1, me.GetProperty("totals").GetProperty("topics").GetInt32());
    }
}
