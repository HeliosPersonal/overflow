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

        var update = await new UpdateModelHandler(catalog, _refresh).Handle(
            new UpdateModelCommand("admin-2", new UpdateModelDto("b", "Better B", 16384, true, true, ModelVisibility.All, Revision: 1)), default);
        var setDefault = await new SetDefaultModelHandler(catalog, _refresh).Handle(new SetDefaultModelCommand("admin-2", "b"), default);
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
}
