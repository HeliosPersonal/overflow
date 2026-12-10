using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ModelCatalogTests(PostgresFixture pg)
{
    private static ModelInput Input(string id, bool enabled = true, ModelVisibility v = ModelVisibility.All,
        int ctx = 8192, bool tools = false) => new(id, id.ToUpperInvariant(), ctx, tools, enabled, v);

    private static ModelCatalog Catalog(ModelsDbContext db, int reserve = 2048) => new(
        db, Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { ReserveTokens = reserve }), TimeProvider.System);

    private async Task<ModelsDbContext> FreshDb()
    {
        var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        return db;
    }

    [DockerFact]
    public async Task FirstModel_BecomesTheDefault_AndSecondDoesNot()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);

        var first = await catalog.CreateAsync(Input("a"), "admin", default);
        var second = await catalog.CreateAsync(Input("b"), "admin", default);

        Assert.True(first.Value.IsDefault);
        Assert.False(second.Value.IsDefault);
        Assert.Equal(("admin", 1), (first.Value.UpdatedBy, first.Value.Revision));
        Assert.True(second.Value.SortOrder > first.Value.SortOrder);
    }

    [DockerFact]
    public async Task FirstModel_MustBeEnabledAndVisibleToEveryone()
    {
        await using var db = await FreshDb();

        var hidden = await Catalog(db).CreateAsync(Input("a", v: ModelVisibility.AdminsOnly), "admin", default);
        var disabled = await Catalog(db).CreateAsync(Input("a", enabled: false), "admin", default);

        Assert.Equal("model_invalid", hidden.Error.Code);
        Assert.Equal("model_invalid", disabled.Error.Code);
    }

    [DockerFact]
    public async Task Create_DuplicateId_IsRejected()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);

        var again = await catalog.CreateAsync(Input("a"), "admin", default);

        Assert.Equal("model_exists", again.Error.Code);
    }

    [DockerFact]
    public async Task Create_ContextWindowBelowReserve_IsRejected()
    {
        await using var db = await FreshDb();

        var result = await Catalog(db, reserve: 4096).CreateAsync(Input("a", ctx: 2048), "admin", default);

        Assert.Equal("model_invalid", result.Error.Code);
        Assert.Equal(0, await db.Catalog.CountAsync());
    }

    [DockerFact]
    public async Task Update_ChangesFields_BumpsRevision_AndRecordsAuthor()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);
        await catalog.CreateAsync(Input("b"), "admin", default);

        var updated = await catalog.UpdateAsync("b", Input("b", tools: true, ctx: 16384, v: ModelVisibility.AdminsOnly), revision: 1, "admin-2", default);

        Assert.True(updated.IsSuccess);
        Assert.Equal((true, 16384, ModelVisibility.AdminsOnly, 2, "admin-2"),
            (updated.Value.SupportsTools, updated.Value.ContextWindow, updated.Value.Visibility, updated.Value.Revision, updated.Value.UpdatedBy));
    }

    [DockerFact]
    public async Task Update_WithStaleRevision_ReturnsConflict()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);

        var result = await catalog.UpdateAsync("a", Input("a", tools: true), revision: 99, "admin", default);

        Assert.Equal("model_conflict", result.Error.Code);
    }

    [DockerFact]
    public async Task Update_CannotChangeId_OrTouchUnknownModel()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);

        var renamed = await catalog.UpdateAsync("a", Input("other"), 1, "admin", default);
        var missing = await catalog.UpdateAsync("zzz", Input("zzz"), 1, "admin", default);

        Assert.Equal("model_invalid", renamed.Error.Code);
        Assert.Equal("model_not_found", missing.Error.Code);
    }

    [DockerFact]
    public async Task Update_DefaultModel_CannotBeDisabledOrHidden()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);

        var disable = await catalog.UpdateAsync("a", Input("a", enabled: false), 1, "admin", default);
        var hide = await catalog.UpdateAsync("a", Input("a", v: ModelVisibility.AdminsOnly), 1, "admin", default);

        Assert.Equal("model_is_default", disable.Error.Code);
        Assert.Equal("model_is_default", hide.Error.Code);
    }

    [DockerFact]
    public async Task SetDefault_SwapsAtomically_AndLeavesExactlyOneDefault()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);
        await catalog.CreateAsync(Input("b"), "admin", default);

        var result = await catalog.SetDefaultAsync("b", "admin", default);

        Assert.True(result.IsSuccess);
        await using var read = pg.CreateModelsDbContext();
        Assert.Equal(["b"], await read.Catalog.Where(m => m.IsDefault).Select(m => m.Id).ToListAsync());
        Assert.Equal(2, (await read.Catalog.SingleAsync(m => m.Id == "a")).Revision); // old default got a revision bump
    }

    [DockerFact]
    public async Task SetDefault_RequiresEnabledAndPublicModel()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);
        await catalog.CreateAsync(Input("hidden", v: ModelVisibility.AdminsOnly), "admin", default);
        await catalog.CreateAsync(Input("off", enabled: false), "admin", default);

        Assert.Equal("model_default_invalid", (await catalog.SetDefaultAsync("hidden", "admin", default)).Error.Code);
        Assert.Equal("model_default_invalid", (await catalog.SetDefaultAsync("off", "admin", default)).Error.Code);
        Assert.Equal("model_not_found", (await catalog.SetDefaultAsync("nope", "admin", default)).Error.Code);
    }

    [DockerFact]
    public async Task Delete_RemovesNonDefault_ButNotTheDefault()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);
        await catalog.CreateAsync(Input("b"), "admin", default);

        var deleteDefault = await catalog.DeleteAsync("a", default);
        var deleteOther = await catalog.DeleteAsync("b", default);
        var deleteMissing = await catalog.DeleteAsync("b", default);

        Assert.Equal("model_is_default", deleteDefault.Error.Code);
        Assert.True(deleteOther.IsSuccess);
        Assert.Equal("model_not_found", deleteMissing.Error.Code);
        Assert.Equal(["a"], await db.Catalog.Select(m => m.Id).ToListAsync());
    }

    [DockerFact]
    public async Task List_ReturnsAllModelsIncludingDisabled_InSortOrder()
    {
        await using var db = await FreshDb();
        var catalog = Catalog(db);
        await catalog.CreateAsync(Input("a"), "admin", default);
        await catalog.CreateAsync(Input("b", enabled: false), "admin", default);

        var list = await catalog.ListAsync(default);

        Assert.Equal(["a", "b"], list.Select(m => m.Id));
    }
}
