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

    private static DailyActiveUser Dau(string user, DateOnly d, int slot = 0) =>
        new() { Id = $"{d}:{slot}:{user}", UserId = user, Date = d, Slot = slot };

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
        var dau = new[] { Dau("u1", D1), Dau("u2", D1), Dau("u1", D3) };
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
    public void ModelShare_UsesVisibleReplies_AndFallsBackToLegacyCountersWhenMissing()
    {
        var withField = Model("a", D1, completed: 3, stopped: 2); // 1 stopped reply was empty
        withField.VisibleReplies = 4;
        var legacy = Model("b", D1, completed: 2, stopped: 1);   // VisibleReplies == null

        var overview = ChatStatsAggregator.SummarizeOverview([], [], [withField, legacy], D1, D1);
        var models = ChatStatsAggregator.SummarizeModels([withField, legacy]);

        Assert.Equal([new ModelShare("a", 4), new ModelShare("b", 3)], overview.ModelShare);
        Assert.Equal([4, 3], models.Select(m => m.Replies));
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
