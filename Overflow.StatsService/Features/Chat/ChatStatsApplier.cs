using Overflow.Contracts;
using Overflow.StatsService.Models;

namespace Overflow.StatsService.Features.Chat;

/// <summary>Pure event → document mutations. The Marten projection only loads/creates docs and calls these.</summary>
public static class ChatStatsApplier
{
    /// <summary>
    /// Failed generations and stopped ones that produced nothing (no completion tokens, i.e. empty content,
    /// so no assistant message was stored) are not visible replies; their prompt tokens still count.
    /// </summary>
    public static bool IsVisibleReply(ChatMessageCompleted e) =>
        e.Status != ChatMessageStatus.Failed
        && !(e.Status == ChatMessageStatus.Stopped && e.CompletionTokens == 0);

    public static void Apply(UserDailyChatStats doc, ChatMessageCompleted e)
    {
        doc.PromptTokens += e.PromptTokens;
        doc.CompletionTokens += e.CompletionTokens;
        if (!IsVisibleReply(e))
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
        // Legacy documents (written before VisibleReplies existed) are seeded from their old counters.
        doc.VisibleReplies ??= doc.Completed + doc.Stopped;
        if (IsVisibleReply(e))
        {
            doc.VisibleReplies++;
        }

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
        if (IsVisibleReply(e))
        {
            doc.Messages++;
        }
    }

    public static void Apply(GlobalDailyStats doc, ChatTopicCreated e) => doc.TopicsCreated++;

    private static int Delta(ChatRating? value, ChatRating target) => value == target ? 1 : 0;
}
