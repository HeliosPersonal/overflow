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
    ILogger<ModelPullService> logger)
{
    /// <summary>A Running row not updated for this long is reported as Interrupted (the pod died mid-pull).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(2);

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
        try
        {
            var lastWrite = time.GetTimestamp();
            PullProgress? unwritten = null;
            await foreach (var progress in ollama.PullAsync(name, stopping))
            {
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

            await FinishAsync(name, ModelPullStatus.Completed, null);
        }
        catch (OperationCanceledException)
        {
            // Shutting down: the row stays Running and is reported as Interrupted once it goes stale.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Pull of {Model} failed", name);
            await FinishAsync(name, ModelPullStatus.Failed, "The pull failed. Check the Ollama logs.");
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
