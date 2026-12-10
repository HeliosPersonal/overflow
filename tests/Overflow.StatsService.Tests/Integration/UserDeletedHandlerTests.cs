using Microsoft.Extensions.Logging.Testing;
using Overflow.Contracts;
using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.MessageHandlers;
using Overflow.StatsService.Models;
using Overflow.StatsService.Tests.Infrastructure;

namespace Overflow.StatsService.Tests.Integration;

[Collection(MartenCollection.Name)]
public class UserDeletedHandlerTests(MartenFixture fx)
{
    [DockerFact]
    public async Task DeletesUserDocsAndArchivesStream_KeepsOthersAndAggregates()
    {
        var gate = new StatsWriteGate(fx.ConnectionString);
        var victim = $"u-{Guid.NewGuid():N}";
        var other = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 5, 1, 9, 0, 0, DateTimeKind.Utc);
        var (day, slot) = ChatStatsIds.SlotOf(at);

        foreach (var user in new[] { victim, other })
        {
            await using var s = fx.Store.LightweightSession();
            await ChatEventsHandler.Handle(TestEvents.Completed(user, model, at: at), TestEvents.NewEnvelope(), s, gate, TestEvents.IntakeLogger, default);
        }

        var logger = new FakeLogger<UserDeletedHandler>();
        await using (var s = fx.Store.LightweightSession())
        {
            await UserDeletedHandler.Handle(new UserDeleted(victim), s, new StatsWriteGate(fx.ConnectionString), logger, default);
        }

        await using var q = fx.Store.QuerySession();
        Assert.Null(await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(victim, day, slot)));
        Assert.Null(await q.LoadAsync<DailyActiveUser>(ChatStatsIds.ActiveUser(victim, day, slot)));
        Assert.Empty(await q.Events.FetchStreamAsync(victim));

        Assert.NotNull(await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(other, day, slot)));
        Assert.Single(await q.Events.FetchStreamAsync(other));
        Assert.Equal(2, (await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily(model, day, slot)))!.Completed); // aggregates kept
        Assert.Contains(victim, logger.Collector.LatestRecord.Message);
    }

    [DockerFact]
    public async Task UserWithoutAnyChatData_DoesNotThrow()
    {
        var logger = new FakeLogger<UserDeletedHandler>();
        await using var s = fx.Store.LightweightSession();

        await UserDeletedHandler.Handle(new UserDeleted($"u-{Guid.NewGuid():N}"), s, new StatsWriteGate(fx.ConnectionString), logger, default);

        Assert.Single(logger.Collector.GetSnapshot());
    }

    [DockerFact]
    public async Task WaitsForStatsWriteGate_SoItCannotInterleaveWithEventIntake()
    {
        var gate = new StatsWriteGate(fx.ConnectionString);
        await using var held = await gate.AcquireAsync(default);

        await using var s = fx.Store.LightweightSession();
        var pending = UserDeletedHandler.Handle(new UserDeleted($"u-{Guid.NewGuid():N}"), s, gate,
            new FakeLogger<UserDeletedHandler>(), default);

        await Task.Delay(500);
        Assert.False(pending.IsCompleted, "cleanup must wait while another writer holds the gate");

        await held.DisposeAsync();
        await pending.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
