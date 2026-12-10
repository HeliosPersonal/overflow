using CommandFlow;
using Marten;
using Overflow.Common;
using Overflow.StatsService.Models;
using ZiggyCreatures.Caching.Fusion;

namespace Overflow.StatsService.Features.Chat.Queries;

// ─── Personal stats (profile) ───────────────────────────────────────────

public record GetMyChatStatsQuery(string UserId, int Days, string? TimeZone = null) : IQuery<MyChatStats>;

public class GetMyChatStatsHandler(IQuerySession session, TimeProvider time)
    : IRequestHandler<GetMyChatStatsQuery, MyChatStats>
{
    public async Task<MyChatStats> Handle(GetMyChatStatsQuery request, CancellationToken cancellationToken)
    {
        var window = StatsWindows.For(time, request.TimeZone, request.Days);
        var docs = await session.Query<UserDailyChatStats>()
            .Where(x => x.UserId == request.UserId && x.Date >= window.FetchFrom && x.Date <= window.FetchTo)
            .ToListAsync(cancellationToken);
        return ChatStatsAggregator.SummarizeUser(window.Within(docs).ToList(), request.Days, window.Zone);
    }
}

// ─── Admin overview ─────────────────────────────────────────────────────

public record GetAdminOverviewQuery(int Days, string? TimeZone = null) : IQuery<AdminOverview>;

public class GetAdminOverviewHandler(IQuerySession session, TimeProvider time)
    : IRequestHandler<GetAdminOverviewQuery, AdminOverview>
{
    public async Task<AdminOverview> Handle(GetAdminOverviewQuery request, CancellationToken cancellationToken)
    {
        var window = StatsWindows.For(time, request.TimeZone, request.Days);
        var globals = await session.Query<GlobalDailyStats>()
            .Where(x => x.Date >= window.FetchFrom && x.Date <= window.FetchTo)
            .ToListAsync(cancellationToken);
        var dau = await session.Query<DailyActiveUser>()
            .Where(x => x.Date >= window.FetchFrom && x.Date <= window.FetchTo)
            .ToListAsync(cancellationToken);
        var models = await session.Query<ModelDailyStats>()
            .Where(x => x.Date >= window.FetchFrom && x.Date <= window.FetchTo)
            .ToListAsync(cancellationToken);
        return ChatStatsAggregator.SummarizeOverview(
            window.Within(globals).ToList(), window.Within(dau).ToList(), window.Within(models).ToList(),
            window.Start, window.End, window.Zone);
    }
}

// ─── Admin models ───────────────────────────────────────────────────────

public record GetAdminModelsQuery(int Days, string? TimeZone = null) : IQuery<IReadOnlyList<ModelSummary>>;

public class GetAdminModelsHandler(IQuerySession session, TimeProvider time)
    : IRequestHandler<GetAdminModelsQuery, IReadOnlyList<ModelSummary>>
{
    public async Task<IReadOnlyList<ModelSummary>> Handle(GetAdminModelsQuery request, CancellationToken cancellationToken)
    {
        var window = StatsWindows.For(time, request.TimeZone, request.Days);
        var models = await session.Query<ModelDailyStats>()
            .Where(x => x.Date >= window.FetchFrom && x.Date <= window.FetchTo)
            .ToListAsync(cancellationToken);
        return ChatStatsAggregator.SummarizeModels(window.Within(models));
    }
}

// ─── Public aggregates (anonymous, cached 5 min) ────────────────────────

public record GetPublicChatStatsQuery(int Days, string? TimeZone = null) : IQuery<PublicChatStats>;

public class GetPublicChatStatsHandler(IQuerySession session, IFusionCache cache, TimeProvider time)
    : IRequestHandler<GetPublicChatStatsQuery, PublicChatStats>
{
    public async Task<PublicChatStats> Handle(GetPublicChatStatsQuery request, CancellationToken cancellationToken)
    {
        var window = StatsWindows.For(time, request.TimeZone, request.Days);
        // Duration = FusionCache:DurationSeconds (300 s = 5 min). Deliberately NOT invalidated per event.
        return (await cache.GetOrSetAsync(CacheKeys.ChatPublic(request.Days, window.Zone.Id), async _ =>
        {
            var globals = await session.Query<GlobalDailyStats>()
                .Where(x => x.Date >= window.FetchFrom && x.Date <= window.FetchTo)
                .ToListAsync(cancellationToken);
            var models = await session.Query<ModelDailyStats>()
                .Where(x => x.Date >= window.FetchFrom && x.Date <= window.FetchTo)
                .ToListAsync(cancellationToken);
            return ChatStatsAggregator.SummarizePublic(window.Within(globals).ToList(), window.Within(models).ToList(), request.Days);
        }, tags: [CacheTags.ChatPublic]))!;
    }
}

internal static class StatsWindows
{
    /// <summary>Unknown zone ids fall back to UTC; the controller rejects them before they get here.</summary>
    public static LocalWindow For(TimeProvider time, string? timeZone, int days)
    {
        TimeZones.TryResolve(timeZone, out var zone);
        return LocalWindow.Create(time.GetUtcNow(), zone, days);
    }
}
