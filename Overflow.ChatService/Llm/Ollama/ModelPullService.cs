using System.Collections.Concurrent;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Llm.Ollama;

/// <summary>
/// Runs Ollama pulls as background tasks (not tied to the HTTP request) and persists their progress in the
/// shared database, so every pod and both environments see the same state.
/// </summary>
public sealed class ModelPullService(
    IServiceScopeFactory scopes,
    IOllamaAdmin ollama,
    TimeProvider time,
    IHostApplicationLifetime lifetime,
    ILogger<ModelPullService> logger,
    TimeSpan? heartbeatInterval = null)
{
    /// <summary>A Running row not updated for this long is reported as Interrupted (the pod died mid-pull).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(2);

    /// <summary>How often a running pull refreshes UpdatedAt, independent of Ollama progress frames.</summary>
    public static readonly TimeSpan DefaultHeartbeat = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan WriteEvery = TimeSpan.FromSeconds(1);

    private readonly ConcurrentDictionary<string, Task> _runs = new();

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    internal Task? RunOf(string name) => _runs.TryGetValue(name, out var run) ? run : null;

    public static ModelPullStatus EffectiveStatus(ModelPull pull, DateTime now) =>
        pull.Status == ModelPullStatus.Running && now - pull.UpdatedAt > StaleAfter ? ModelPullStatus.Interrupted : pull.Status;

    public async Task<Result<ModelPull, ChatError>> StartAsync(string name, CancellationToken ct)
    {
        if (!ModelRules.IsValidId(name))
        {
            return DomainErrors.ModelInvalid("Invalid model name.");
        }

        // A pull still running in this pod is in progress, whatever the (possibly stale) row says.
        if (_runs.TryGetValue(name, out var live) && !live.IsCompleted)
        {
            return DomainErrors.PullInProgress;
        }

        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ModelsDbContext>();
        var now = Now;

        var pull = await db.Pulls.FirstOrDefaultAsync(p => p.Name == name, ct);
        if (pull is not null && EffectiveStatus(pull, now) == ModelPullStatus.Running)
        {
            return DomainErrors.PullInProgress;
        }

        if (pull is null)
        {
            pull = new ModelPull { Name = name };
            db.Pulls.Add(pull);
        }

        pull.Status = ModelPullStatus.Running;
        pull.Completed = 0;
        pull.Total = 0;
        pull.Error = null;
        pull.StartedAt = now;
        pull.UpdatedAt = now;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Lost a race with another start (possibly from the other environment).
            return DomainErrors.PullInProgress;
        }

        _runs[name] = Task.Run(() => RunAsync(name), CancellationToken.None);
        return pull;
    }

    private async Task RunAsync(string name)
    {
        var stopping = lifetime.ApplicationStopping;
        using var heartbeatCts = new CancellationTokenSource();
        var heartbeat = HeartbeatAsync(name, heartbeatCts.Token);
        try
        {
            var lastWrite = time.GetTimestamp();
            PullProgress? unwritten = null;
            string? lastStatus = null;
            await foreach (var progress in ollama.PullAsync(name, stopping))
            {
                lastStatus = progress.Status;
                if (time.GetElapsedTime(lastWrite) < WriteEvery)
                {
                    unwritten = progress;
                    continue;
                }

                lastWrite = time.GetTimestamp();
                unwritten = null;
                await WriteProgressAsync(name, progress);
            }

            // The throttle may have swallowed the final sizes; persist them before completing.
            if (unwritten is not null)
            {
                await WriteProgressAsync(name, unwritten);
            }

            await StopHeartbeatAsync();
            // Ollama signals a finished pull with a final "success" status; a stream that just ends is not one.
            if (string.Equals(lastStatus, "success", StringComparison.OrdinalIgnoreCase))
            {
                await FinishAsync(name, ModelPullStatus.Completed, null);
            }
            else
            {
                logger.LogWarning("Pull of {Model} ended without success (last status: {Status})", name, lastStatus);
                await FinishAsync(name, ModelPullStatus.Failed, "The pull did not finish successfully. Check the Ollama logs.");
            }
        }
        catch (OperationCanceledException)
        {
            // Shutting down: the row stays Running and is reported as Interrupted once it goes stale.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Pull of {Model} failed", name);
            await StopHeartbeatAsync();
            await FinishAsync(name, ModelPullStatus.Failed, "The pull failed. Check the Ollama logs.");
        }
        finally
        {
            await StopHeartbeatAsync();
        }

        async Task StopHeartbeatAsync()
        {
            await heartbeatCts.CancelAsync();
            await heartbeat;
        }
    }

    /// <summary>Keeps a Running row fresh while Ollama is silent; only ever touches UpdatedAt of a Running row.</summary>
    private async Task HeartbeatAsync(string name, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(heartbeatInterval ?? DefaultHeartbeat, time);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<ModelsDbContext>();
                    var now = Now;
                    await db.Pulls.Where(p => p.Name == name && p.Status == ModelPullStatus.Running)
                        .ExecuteUpdateAsync(s => s.SetProperty(p => p.UpdatedAt, now), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Heartbeat for the pull of {Model} failed", name);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The pull ended.
        }
    }

    private async Task WriteProgressAsync(string name, PullProgress progress)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ModelsDbContext>();
        var now = Now;
        // Status lines without a size ("pulling manifest") only keep the row fresh.
        if (progress.Total <= 0)
        {
            await db.Pulls.Where(p => p.Name == name).ExecuteUpdateAsync(s => s.SetProperty(p => p.UpdatedAt, now));
            return;
        }

        await db.Pulls.Where(p => p.Name == name).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.Completed, progress.Completed)
            .SetProperty(p => p.Total, progress.Total)
            .SetProperty(p => p.UpdatedAt, now));
    }

    private async Task FinishAsync(string name, ModelPullStatus status, string? error)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ModelsDbContext>();
        var now = Now;
        await db.Pulls.Where(p => p.Name == name).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.Status, status)
            .SetProperty(p => p.Error, error)
            .SetProperty(p => p.Completed, p => status == ModelPullStatus.Completed ? p.Total : p.Completed)
            .SetProperty(p => p.UpdatedAt, now));
    }
}
