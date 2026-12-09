using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm.Ollama;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ModelPullServiceTests(PostgresFixture pg)
{
    private (ModelPullService Service, FakeOllamaAdmin Ollama) Create()
    {
        var ollama = new FakeOllamaAdmin();
        // Each scope gets its own context against the fixture's database; the container disposes it with the scope.
        var services = new ServiceCollection()
            .AddScoped<ModelsDbContext>(_ => pg.CreateModelsDbContext())
            .BuildServiceProvider();
        var service = new ModelPullService(
            services.GetRequiredService<IServiceScopeFactory>(), ollama, TimeProvider.System,
            new FakeHostLifetime(), new FakeLogger<ModelPullService>());
        return (service, ollama);
    }

    private async Task Reset()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
    }

    [DockerFact]
    public async Task Pull_RunsInTheBackground_AndEndsCompleted()
    {
        await Reset();
        var (service, _) = Create();

        var started = await service.StartAsync("qwen3:8b", default);
        await service.RunOf("qwen3:8b")!;

        Assert.True(started.IsSuccess);
        await using var db = pg.CreateModelsDbContext();
        var pull = await db.Pulls.AsNoTracking().SingleAsync(p => p.Name == "qwen3:8b");
        Assert.Equal((ModelPullStatus.Completed, 100L, 100L), (pull.Status, pull.Completed, pull.Total));
        Assert.Null(pull.Error);
    }

    [DockerFact]
    public async Task Pull_Failure_IsStoredAsFailed_WithASafeMessage()
    {
        await Reset();
        var (service, ollama) = Create();
        ollama.ThrowOnPull = true;

        await service.StartAsync("m:1", default);
        await service.RunOf("m:1")!;

        await using var db = pg.CreateModelsDbContext();
        var pull = await db.Pulls.AsNoTracking().SingleAsync();
        Assert.Equal(ModelPullStatus.Failed, pull.Status);
        Assert.DoesNotContain("ollama down", pull.Error);
        Assert.False(string.IsNullOrWhiteSpace(pull.Error));
    }

    [DockerFact]
    public async Task SecondPull_OfTheSameModel_WhileRunning_IsRejected()
    {
        await Reset();
        var (service, ollama) = Create();
        var release = new TaskCompletionSource();
        ollama.OnPull = _ => release.Task;

        var first = await service.StartAsync("slow:1", default);
        var second = await service.StartAsync("slow:1", default);
        release.SetResult();
        await service.RunOf("slow:1")!;

        Assert.True(first.IsSuccess);
        Assert.Equal("pull_in_progress", second.Error.Code);
    }

    [DockerFact]
    public async Task AFinishedPull_CanBeStartedAgain()
    {
        await Reset();
        var (service, _) = Create();
        await service.StartAsync("m:1", default);
        await service.RunOf("m:1")!;

        var again = await service.StartAsync("m:1", default);
        await service.RunOf("m:1")!;

        Assert.True(again.IsSuccess);
    }

    [DockerFact]
    public async Task InvalidName_IsRejected_AndNothingIsStored()
    {
        await Reset();
        var (service, _) = Create();

        var result = await service.StartAsync("bad name;", default);

        Assert.Equal("model_invalid", result.Error.Code);
        await using var db = pg.CreateModelsDbContext();
        Assert.Equal(0, await db.Pulls.CountAsync());
    }

    [Fact]
    public void AStaleRunningPull_IsReportedAsInterrupted()
    {
        var now = DateTime.UtcNow;
        var fresh = new ModelPull { Name = "a", Status = ModelPullStatus.Running, UpdatedAt = now.AddSeconds(-30) };
        var stale = new ModelPull { Name = "b", Status = ModelPullStatus.Running, UpdatedAt = now - ModelPullService.StaleAfter - TimeSpan.FromSeconds(1) };
        var done = new ModelPull { Name = "c", Status = ModelPullStatus.Completed, UpdatedAt = now.AddDays(-1) };

        Assert.Equal(ModelPullStatus.Running, ModelPullService.EffectiveStatus(fresh, now));
        Assert.Equal(ModelPullStatus.Interrupted, ModelPullService.EffectiveStatus(stale, now));
        Assert.Equal(ModelPullStatus.Completed, ModelPullService.EffectiveStatus(done, now));
    }

    [DockerFact]
    public async Task AnInterruptedPull_CanBeRestarted()
    {
        await Reset();
        await using (var db = pg.CreateModelsDbContext())
        {
            var old = DateTime.UtcNow - ModelPullService.StaleAfter - TimeSpan.FromMinutes(1);
            db.Pulls.Add(new ModelPull { Name = "m:1", Status = ModelPullStatus.Running, StartedAt = old, UpdatedAt = old });
            await db.SaveChangesAsync();
        }

        var (service, _) = Create();
        var result = await service.StartAsync("m:1", default);
        await service.RunOf("m:1")!;

        Assert.True(result.IsSuccess);
    }
}
