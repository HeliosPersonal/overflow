using Marten;
using Overflow.StatsService.Models;
using Overflow.StatsService.Projections;

namespace Overflow.StatsService.Infrastructure;

/// <summary>
/// One-time migration from UTC-day documents to 15-minute UTC-slot documents. Day buckets cannot be re-bucketed, so the
/// projection is rebuilt from the Marten event stream. Runs under the write gate (intake waits) and is recorded by a
/// marker document, so it is a no-op on every later start and when several pods start together.
/// </summary>
public sealed class ChatStatsSlotMigration(
    IDocumentStore store, StatsWriteGate gate, ILogger<ChatStatsSlotMigration> logger) : IHostedService
{
    public const string MarkerId = "chat-stats-slots-v1";

    public async Task StartAsync(CancellationToken cancellationToken) => await RunAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task RunAsync(CancellationToken ct)
    {
        await using var _ = await gate.AcquireAsync(ct);
        await using var session = store.LightweightSession();
        if (await session.LoadAsync<StatsSchemaMarker>(MarkerId, ct) is not null)
        {
            return;
        }

        logger.LogInformation("Rebuilding chat statistics into 15-minute slots from the event stream");
        // Day-granularity documents are incompatible with slot ids, so clear them explicitly before replaying events.
        session.DeleteWhere<UserDailyChatStats>(_ => true);
        session.DeleteWhere<ModelDailyStats>(_ => true);
        session.DeleteWhere<GlobalDailyStats>(_ => true);
        session.DeleteWhere<DailyActiveUser>(_ => true);
        await session.SaveChangesAsync(ct);

        using var daemon = await store.BuildProjectionDaemonAsync();
        await daemon.RebuildProjectionAsync<ChatStatsProjection>(ct);

        session.Store(new StatsSchemaMarker { Id = MarkerId, AppliedAtUtc = DateTime.UtcNow });
        await session.SaveChangesAsync(ct);
        logger.LogInformation("Chat statistics rebuilt");
    }
}
