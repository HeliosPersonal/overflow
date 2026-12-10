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
    public async Task MyStats_UsesTheViewersTimeZoneForTodayAndDays()
    {
        // 22:24 UTC on 9 Mar 2032 is already 00:24 on 10 Mar in Kyiv.
        var utcDay = new DateOnly(2032, 3, 9);
        var me = $"u-{Guid.NewGuid():N}";
        await Seed(new UserDailyChatStats
        {
            Id = ChatStatsIds.UserDaily(me, utcDay, 89), UserId = me, Date = utcDay, Slot = 89, Messages = 2, ByModel = { ["a"] = 2 },
        });
        var now = new FixedTimeProvider(new DateTimeOffset(2032, 3, 9, 22, 30, 0, TimeSpan.Zero));

        await using var q = fx.Store.QuerySession();
        var utc = await new GetMyChatStatsHandler(q, now).Handle(new GetMyChatStatsQuery(me, 7), default);
        var kyiv = await new GetMyChatStatsHandler(q, now).Handle(new GetMyChatStatsQuery(me, 7, "Europe/Kyiv"), default);

        Assert.Equal(new DateOnly(2032, 3, 9), Assert.Single(utc.Daily).Date);
        Assert.Equal(new DateOnly(2032, 3, 10), Assert.Single(kyiv.Daily).Date);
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
