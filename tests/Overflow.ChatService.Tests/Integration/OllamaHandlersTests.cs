using Overflow.ChatService.Features.Models.Commands;
using Overflow.ChatService.Features.Models.Queries;
using Overflow.ChatService.Llm.Ollama;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class OllamaHandlersTests(PostgresFixture pg)
{
    [DockerFact]
    public async Task ListInstalled_MapsTheOllamaModels()
    {
        var ollama = new FakeOllamaAdmin { Installed = [new OllamaModelInfo("qwen3:8b", 5_000_000_000, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc))] };

        var result = await new ListInstalledModelsHandler(ollama).Handle(new ListInstalledModelsQuery(), default);

        var m = Assert.Single(result.Value);
        Assert.Equal(("qwen3:8b", 5_000_000_000), (m.Name, m.Size));
    }

    [DockerFact]
    public async Task ListInstalled_WhenOllamaIsDown_ReturnsUnavailable()
    {
        var result = await new ListInstalledModelsHandler(new FakeOllamaAdmin { ThrowOnList = true }).Handle(new ListInstalledModelsQuery(), default);

        Assert.Equal("ollama_unavailable", result.Error.Code);
    }

    [DockerFact]
    public async Task DeleteWeights_IsRefused_WhileTheModelIsEnabledInTheCatalog()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        db.Catalog.Add(new CatalogModel { Id = "live:1", DisplayName = "Live", ContextWindow = 8192, Enabled = true, IsDefault = true, UpdatedAt = DateTime.UtcNow });
        db.Catalog.Add(new CatalogModel { Id = "off:1", DisplayName = "Off", ContextWindow = 8192, Enabled = false, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var ollama = new FakeOllamaAdmin();
        var handler = new DeleteOllamaModelHandler(db, ollama);

        var refused = await handler.Handle(new DeleteOllamaModelCommand("live:1"), default);
        var allowedDisabled = await handler.Handle(new DeleteOllamaModelCommand("off:1"), default);
        var allowedUnknown = await handler.Handle(new DeleteOllamaModelCommand("not-in-catalog:1"), default);

        Assert.Equal("model_enabled", refused.Error.Code);
        Assert.True(allowedDisabled.IsSuccess);
        Assert.True(allowedUnknown.IsSuccess);
        Assert.Equal(["off:1", "not-in-catalog:1"], ollama.Deleted);
    }

    [DockerFact]
    public async Task DeleteWeights_RejectsInvalidNames()
    {
        await using var db = pg.CreateModelsDbContext();
        var ollama = new FakeOllamaAdmin();

        var result = await new DeleteOllamaModelHandler(db, ollama).Handle(new DeleteOllamaModelCommand("bad name;"), default);

        Assert.Equal("model_invalid", result.Error.Code);
        Assert.Empty(ollama.Deleted);
    }

    [DockerFact]
    public async Task ListPulls_ReturnsRecentPulls_WithTheEffectiveStatus()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        var now = DateTime.UtcNow;
        db.Pulls.Add(new ModelPull { Name = "fresh:1", Status = ModelPullStatus.Running, StartedAt = now, UpdatedAt = now });
        db.Pulls.Add(new ModelPull { Name = "stale:1", Status = ModelPullStatus.Running, StartedAt = now.AddMinutes(-10), UpdatedAt = now.AddMinutes(-10) });
        db.Pulls.Add(new ModelPull { Name = "ancient:1", Status = ModelPullStatus.Completed, StartedAt = now.AddDays(-3), UpdatedAt = now.AddDays(-3) });
        await db.SaveChangesAsync();

        var result = await new ListPullsHandler(db, TimeProvider.System).Handle(new ListPullsQuery(), default);

        Assert.Equal(["fresh:1", "stale:1"], result.Select(p => p.Name));
        Assert.Equal([ModelPullStatus.Running, ModelPullStatus.Interrupted], result.Select(p => p.Status));
    }
}
