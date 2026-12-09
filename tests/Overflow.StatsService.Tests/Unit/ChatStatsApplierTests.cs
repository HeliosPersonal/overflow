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

    [Fact]
    public void EmptyStoppedReply_IsNotAVisibleMessage_ButCountsPromptTokens()
    {
        var user = NewUser();
        var global = NewGlobal();
        var empty = TestEvents.Completed(status: ChatMessageStatus.Stopped, prompt: 9, completion: 0);

        ChatStatsApplier.Apply(user, empty);
        ChatStatsApplier.Apply(global, empty);

        Assert.Equal(0, user.Messages);
        Assert.Empty(user.ByModel);
        Assert.Equal(0, global.Messages);
        Assert.Equal(9, user.PromptTokens);
        Assert.Equal(9, global.PromptTokens);
    }

    [Fact]
    public void ModelDoc_VisibleReplies_ExcludesFailedAndEmptyStopped()
    {
        var doc = new ModelDailyStats { Id = "m1:2031-01-05", ModelId = "m1" };

        ChatStatsApplier.Apply(doc, TestEvents.Completed());
        ChatStatsApplier.Apply(doc, TestEvents.Completed(status: ChatMessageStatus.Stopped, completion: 3));
        ChatStatsApplier.Apply(doc, TestEvents.Completed(status: ChatMessageStatus.Stopped, completion: 0));
        ChatStatsApplier.Apply(doc, TestEvents.Completed(status: ChatMessageStatus.Failed, completion: 0));

        Assert.Equal(2, doc.VisibleReplies);
        Assert.Equal(1, doc.Completed);
        Assert.Equal(2, doc.Stopped); // raw attempt counters stay untouched
        Assert.Equal(1, doc.Failed);
    }

    [Fact]
    public void ModelDoc_LegacyWithoutVisibleReplies_IsSeededFromOldCounters()
    {
        var doc = new ModelDailyStats { Id = "m1:2031-01-05", ModelId = "m1", Completed = 4, Stopped = 1 };

        ChatStatsApplier.Apply(doc, TestEvents.Completed());

        Assert.Equal(6, doc.VisibleReplies);
    }
}
