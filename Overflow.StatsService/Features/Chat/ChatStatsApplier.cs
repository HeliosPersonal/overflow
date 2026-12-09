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
