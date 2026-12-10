using Overflow.Contracts;
using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.MessageHandlers;
using Overflow.StatsService.Models;
using Overflow.StatsService.Tests.Infrastructure;

namespace Overflow.StatsService.Tests.Integration;

[Collection(MartenCollection.Name)]
public class ChatEventsHandlerTests(MartenFixture fx)
{
    private StatsWriteGate Gate => new(fx.ConnectionString);

    [DockerFact]
    public async Task Completed_AppendsToUserStream_AndProjects()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 4, 1, 9, 0, 0, DateTimeKind.Utc);

        await using (var s = fx.Store.LightweightSession())
        {
            await ChatEventsHandler.Handle(TestEvents.Completed(user, model, at: at), TestEvents.NewEnvelope(), s, Gate, TestEvents.IntakeLogger, default);
        }

        await using var q = fx.Store.QuerySession();
        var events = await q.Events.FetchStreamAsync(user);
        Assert.Single(events);
        Assert.IsType<ChatMessageCompleted>(events[0].Data);
        Assert.Equal(1, (await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, new DateOnly(2031, 4, 1), ChatStatsIds.SlotOf(at).Slot)))!.Messages);
    }

    [DockerFact]
    public async Task AllFourEventTypes_AreAppendedToTheSameStream()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 4, 2, 9, 0, 0, DateTimeKind.Utc);

        await using (var s = fx.Store.LightweightSession())
        {
            await ChatEventsHandler.Handle(TestEvents.TopicCreated(user, at: at), TestEvents.NewEnvelope(), s, Gate, TestEvents.IntakeLogger, default);
        }
        await using (var s = fx.Store.LightweightSession())
        {
            await ChatEventsHandler.Handle(TestEvents.Completed(user, at: at), TestEvents.NewEnvelope(), s, Gate, TestEvents.IntakeLogger, default);
        }
        await using (var s = fx.Store.LightweightSession())
        {
            await ChatEventsHandler.Handle(TestEvents.Rated(null, ChatRating.Up, user, at: at), TestEvents.NewEnvelope(), s, Gate, TestEvents.IntakeLogger, default);
        }
        await using (var s = fx.Store.LightweightSession())
        {
            await ChatEventsHandler.Handle(TestEvents.TopicDeleted(user, at), TestEvents.NewEnvelope(), s, Gate, TestEvents.IntakeLogger, default);
        }

        await using var q = fx.Store.QuerySession();
        var events = await q.Events.FetchStreamAsync(user);
        Assert.Equal(4, events.Count);
    }

    [DockerFact]
    public async Task ConcurrentCompletedEvents_ForTheSameKeys_DoNotLoseUpdates()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 4, 3, 9, 0, 0, DateTimeKind.Utc);
        var (day, slot) = ChatStatsIds.SlotOf(at);
        var gate = Gate;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            await using var s = fx.Store.LightweightSession();
            await ChatEventsHandler.Handle(TestEvents.Completed(user, model, at: at), TestEvents.NewEnvelope(), s, gate, TestEvents.IntakeLogger, default);
        }));

        await using var q = fx.Store.QuerySession();
        var u = await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, day, slot));
        var m = await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily(model, day, slot));
        Assert.Equal(20, u!.Messages);
        Assert.Equal(20, m!.Completed);
        Assert.Equal(20, m.LatencyBuckets.Sum());
    }

    [DockerFact]
    public async Task SameEnvelopeDeliveredTwice_IsAppendedAndProjectedOnce_DifferentEnvelopesAreBothCounted()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 4, 4, 9, 0, 0, DateTimeKind.Utc);
        var (day, slot) = ChatStatsIds.SlotOf(at);
        var evt = TestEvents.Completed(user, model, at: at);
        var envelope = TestEvents.NewEnvelope();

        foreach (var (e, env) in new[] { (evt, envelope), (evt, envelope), (TestEvents.Completed(user, model, at: at), TestEvents.NewEnvelope()) })
        {
            await using var s = fx.Store.LightweightSession();
            await ChatEventsHandler.Handle(e, env, s, Gate, TestEvents.IntakeLogger, default);
        }

        await using var q = fx.Store.QuerySession();
        Assert.Equal(2, (await q.Events.FetchStreamAsync(user)).Count);
        Assert.Equal(2, (await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, day, slot)))!.Messages);
        Assert.Equal(2, (await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily(model, day, slot)))!.Completed);
    }
}
