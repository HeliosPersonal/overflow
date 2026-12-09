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
                    g.Key, g.Sum(VisibleReplies), completed, stopped, failed,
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
            .Select(g => new ModelShare(g.Key, g.Sum(VisibleReplies)))
            .Where(s => s.Messages > 0)
            .OrderByDescending(s => s.Messages)
            .ThenBy(s => s.ModelId, StringComparer.Ordinal)
            .Take(take)
            .ToList();

    /// <summary>Visible replies of one document; legacy documents without the counter fall back to Completed + Stopped.</summary>
    private static int VisibleReplies(ModelDailyStats d) => d.VisibleReplies ?? d.Completed + d.Stopped;

    private static double? Share(int part, int whole) => whole == 0 ? null : (double)part / whole;
}
