using Marten;
using Microsoft.Extensions.Logging.Abstractions;
using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.Models;
using Overflow.StatsService.Tests.Infrastructure;

namespace Overflow.StatsService.Tests.Integration;

[Collection(MartenCollection.Name)]
public class ChatStatsSlotMigrationTests(MartenFixture fx)
{
    [DockerFact]
    public async Task Run_RebuildsLegacyDayDocumentsIntoSlots_Once()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2033, 6, 1, 22, 24, 0, DateTimeKind.Utc);
        await using (var s = fx.Store.LightweightSession())
        {
            s.Events.Append(user, TestEvents.Completed(user, model, at: at));
            await s.SaveChangesAsync();

            // A day-granularity document written by the previous version (no Slot, day-only id).
            s.Store(new UserDailyChatStats { Id = $"{user}:2033-06-01", UserId = user, Date = new DateOnly(2033, 6, 1), Messages = 99 });
            await s.SaveChangesAsync();
        }

        var migration = new ChatStatsSlotMigration(fx.Store, new StatsWriteGate(fx.ConnectionString), NullLogger<ChatStatsSlotMigration>.Instance);
        await migration.RunAsync(default);

        var (day, slot) = ChatStatsIds.SlotOf(at);
        await using var q = fx.Store.QuerySession();
        Assert.Null(await q.LoadAsync<UserDailyChatStats>($"{user}:2033-06-01"));
        var rebuilt = await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, day, slot));
        Assert.NotNull(rebuilt);
        Assert.Equal(1, rebuilt.Messages);
        Assert.Equal(89, rebuilt.Slot);
        Assert.NotNull(await q.LoadAsync<StatsSchemaMarker>(ChatStatsSlotMigration.MarkerId));

        // Second run is a no-op: a fresh legacy document survives.
        await using (var s = fx.Store.LightweightSession())
        {
            s.Store(new UserDailyChatStats { Id = $"{user}:legacy2", UserId = user, Date = new DateOnly(2033, 6, 2), Messages = 1 });
            await s.SaveChangesAsync();
        }

        await migration.RunAsync(default);
        await using var q2 = fx.Store.QuerySession();
        Assert.NotNull(await q2.LoadAsync<UserDailyChatStats>($"{user}:legacy2"));
    }
}
