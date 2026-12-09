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
