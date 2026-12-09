using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ModelsDbTests(PostgresFixture pg)
{
    private static CatalogModel Model(string id, bool isDefault = false) => new()
    {
        Id = id, DisplayName = id.ToUpperInvariant(), ContextWindow = 8192, IsDefault = isDefault, UpdatedAt = DateTime.UtcNow,
    };

    [DockerFact]
    public async Task CatalogModel_RoundTrips_WithVisibilityAsString()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        var model = Model("m1");
        model.SupportsTools = true;
        model.Visibility = ModelVisibility.AdminsOnly;
        model.UpdatedBy = "admin-1";
        db.Catalog.Add(model);
        await db.SaveChangesAsync();

        await using var read = pg.CreateModelsDbContext();
        var saved = await read.Catalog.SingleAsync();
        Assert.Equal(("m1", "M1", 8192, true, true), (saved.Id, saved.DisplayName, saved.ContextWindow, saved.SupportsTools, saved.Enabled));
        Assert.Equal(ModelVisibility.AdminsOnly, saved.Visibility);
        Assert.Equal(1, saved.Revision);
        Assert.Equal("admin-1", saved.UpdatedBy);
    }

    [DockerFact]
    public async Task OnlyOneModelCanBeTheDefault()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        db.Catalog.AddRange(Model("a", isDefault: true), Model("b", isDefault: true));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [DockerFact]
    public async Task ManyNonDefaultModels_AreAllowed()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        db.Catalog.AddRange(Model("a", isDefault: true), Model("b"), Model("c"));

        await db.SaveChangesAsync();

        Assert.Equal(3, await db.Catalog.CountAsync());
    }

    [DockerFact]
    public async Task ModelPull_RoundTrips_WithStatusAsString()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        var now = DateTime.UtcNow;
        db.Pulls.Add(new ModelPull { Name = "qwen3:8b", Status = ModelPullStatus.Running, Completed = 5, Total = 10, StartedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync();

        await using var read = pg.CreateModelsDbContext();
        var pull = await read.Pulls.SingleAsync();
        Assert.Equal((ModelPullStatus.Running, 5L, 10L), (pull.Status, pull.Completed, pull.Total));
        var raw = await read.Database.SqlQueryRaw<string>("SELECT \"Status\" AS \"Value\" FROM model_pulls").SingleAsync();
        Assert.Equal("Running", raw);
    }
}
