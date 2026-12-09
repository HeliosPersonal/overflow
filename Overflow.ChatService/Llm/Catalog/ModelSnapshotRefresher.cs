namespace Overflow.ChatService.Llm.Catalog;

public interface IModelSnapshotRefresh
{
    /// <summary>Reloads the snapshot now. Never throws (failures keep the last good snapshot).</summary>
    Task RefreshAsync(CancellationToken ct);
}

/// <summary>Keeps <see cref="ModelSnapshotHolder"/> in sync with the shared catalog: every 30 s and after local writes.</summary>
public sealed class ModelSnapshotRefresher(
    IServiceScopeFactory scopes,
    ModelSnapshotHolder holder,
    ILogger<ModelSnapshotRefresher> logger) : BackgroundService, IModelSnapshotRefresh
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    public async Task RefreshAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var snapshot = await scope.ServiceProvider.GetRequiredService<IModelSnapshotLoader>().LoadAsync(ct);
            if (snapshot is not null)
            {
                holder.Set(snapshot);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not refresh the model catalog snapshot; keeping the last good one");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RefreshAsync(stoppingToken);
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RefreshAsync(stoppingToken);
        }
    }
}
