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
