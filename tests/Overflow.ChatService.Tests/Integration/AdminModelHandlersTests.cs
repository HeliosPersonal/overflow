using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Features.Models.Commands;
using Overflow.ChatService.Features.Models.Queries;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class AdminModelHandlersTests(PostgresFixture pg)
{
    private readonly FakeSnapshotRefresh _refresh = new();

    private static ModelCatalog Catalog(ModelsDbContext db) => new(
        db, Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions()), TimeProvider.System);

    internal static FakeOllamaAdmin Ollama(params string[] installed) =>
        new() { Installed = [.. installed.Select(n => new Overflow.ChatService.Llm.Ollama.OllamaModelInfo(n, 1, DateTime.UtcNow))] };

    private async Task<ModelsDbContext> FreshDb()
    {
        var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        return db;
    }

    private static CreateModelCommand Create(string id, bool enabled = true) =>
        new("admin-1", new CreateModelDto(id, id.ToUpperInvariant(), 8192, false, enabled, ModelVisibility.All));

    [DockerFact]
    public async Task Create_ReturnsTheDto_AndRefreshesTheSnapshot()
    {
        await using var db = await FreshDb();

        var result = await new CreateModelHandler(Catalog(db), _refresh).Handle(Create("a"), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(("a", true, 1, "admin-1"), (result.Value.Id, result.Value.IsDefault, result.Value.Revision, result.Value.UpdatedBy));
        Assert.Equal(1, _refresh.Calls);
    }

    [DockerFact]
    public async Task FailedWrites_DoNotRefreshTheSnapshot()
    {
        await using var db = await FreshDb();
        var handler = new CreateModelHandler(Catalog(db), _refresh);
        await handler.Handle(Create("a"), default);

        var duplicate = await handler.Handle(Create("a"), default);

        Assert.Equal("model_exists", duplicate.Error.Code);
        Assert.Equal(1, _refresh.Calls);
    }

    [DockerFact]
    public async Task Update_SetDefault_Delete_AndList_Work_EndToEnd()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("a"), default);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("b"), default);

        var update = await new UpdateModelHandler(catalog, Ollama("a", "b"), _refresh).Handle(
            new UpdateModelCommand("admin-2", new UpdateModelDto("b", "Better B", 16384, true, true, ModelVisibility.All, Revision: 1)), default);
        var setDefault = await new SetDefaultModelHandler(catalog, Ollama("a", "b"), _refresh).Handle(new SetDefaultModelCommand("admin-2", "b"), default);
        // Each HTTP request gets its own scoped DbContext; SetDefault clears the old default with ExecuteUpdate,
        // which leaves this shared context's tracked "a" stale, so start the delete requests from a clean tracker.
        db.ChangeTracker.Clear();
        var deleteDefault = await new DeleteModelHandler(catalog, _refresh).Handle(new DeleteModelCommand("b"), default);
        var deleteOld = await new DeleteModelHandler(catalog, _refresh).Handle(new DeleteModelCommand("a"), default);
        var list = await new ListAdminModelsHandler(catalog).Handle(new ListAdminModelsQuery(), default);

        Assert.True(update.IsSuccess);
        Assert.Equal(("Better B", true, 2), (update.Value.DisplayName, update.Value.SupportsTools, update.Value.Revision));
        Assert.True(setDefault.Value.IsDefault);
        Assert.Equal("model_is_default", deleteDefault.Error.Code);
        Assert.True(deleteOld.IsSuccess);
        Assert.Equal(["b"], list.Select(m => m.Id));
    }

    private static UpdateModelCommand Update(string id, bool enabled, string name = "X", int revision = 1) =>
        new("admin-2", new UpdateModelDto(id, name, 8192, false, enabled, ModelVisibility.All, Revision: revision));

    [DockerFact]
    public async Task SetDefault_InstalledModel_Succeeds()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("a"), default);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("b"), default);

        var result = await new SetDefaultModelHandler(catalog, Ollama("b"), _refresh).Handle(new SetDefaultModelCommand("u", "b"), default);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.IsDefault);
    }

    [DockerFact]
    public async Task SetDefault_NotInstalled_ReturnsModelNotInstalled_AndLeavesCatalogUnchanged()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("a"), default);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("b"), default);
        var refreshes = _refresh.Calls;

        var result = await new SetDefaultModelHandler(catalog, Ollama("a"), _refresh).Handle(new SetDefaultModelCommand("u", "b"), default);

        Assert.Equal("model_not_installed", result.Error.Code);
        Assert.Equal(ChatErrorKind.Validation, result.Error.Kind);
        Assert.Equal(refreshes, _refresh.Calls);
        var list = await catalog.ListAsync(default);
        Assert.Equal(["a"], list.Where(m => m.IsDefault).Select(m => m.Id));
    }

    [DockerFact]
    public async Task SetDefault_OllamaDown_ReturnsOllamaUnavailable()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("a"), default);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("b"), default);
        var ollama = Ollama("b");
        ollama.ThrowOnList = true;

        var result = await new SetDefaultModelHandler(catalog, ollama, _refresh).Handle(new SetDefaultModelCommand("u", "b"), default);

        Assert.Equal("ollama_unavailable", result.Error.Code);
    }

    [DockerFact]
    public async Task Update_EnablingNotInstalledModel_ReturnsModelNotInstalled_AndLeavesRowUnchanged()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("a"), default);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("b", enabled: false), default);

        var result = await new UpdateModelHandler(catalog, Ollama("a"), _refresh).Handle(Update("b", enabled: true), default);

        Assert.Equal("model_not_installed", result.Error.Code);
        var b = (await catalog.ListAsync(default)).Single(m => m.Id == "b");
        Assert.False(b.Enabled);
        Assert.Equal(1, b.Revision);
    }

    [DockerFact]
    public async Task Update_EnablingNotInstalledModel_WhenOllamaDown_ReturnsOllamaUnavailable()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("a"), default);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("b", enabled: false), default);
        var ollama = Ollama("b");
        ollama.ThrowOnList = true;

        var result = await new UpdateModelHandler(catalog, ollama, _refresh).Handle(Update("b", enabled: true), default);

        Assert.Equal("ollama_unavailable", result.Error.Code);
    }

    [DockerFact]
    public async Task Update_EnablingInstalledModel_Succeeds()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("a"), default);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("b", enabled: false), default);

        var result = await new UpdateModelHandler(catalog, Ollama("b"), _refresh).Handle(Update("b", enabled: true), default);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Enabled);
    }

    [DockerFact]
    public async Task Update_NotTurningEnabledOn_IsNotCheckedAgainstOllama()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("a"), default);
        await new CreateModelHandler(catalog, _refresh).Handle(Create("b", enabled: false), default);
        var ollama = Ollama();
        ollama.ThrowOnList = true;

        var result = await new UpdateModelHandler(catalog, ollama, _refresh).Handle(Update("b", enabled: false, name: "Renamed"), default);

        Assert.True(result.IsSuccess);
        Assert.Equal("Renamed", result.Value.DisplayName);
    }
}
