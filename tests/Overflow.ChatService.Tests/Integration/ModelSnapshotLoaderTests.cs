using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ModelSnapshotLoaderTests(PostgresFixture pg)
{
    private static CatalogModel Row(string id, bool enabled = true, bool isDefault = false,
        ModelVisibility v = ModelVisibility.All, int order = 0, bool tools = false) => new()
    {
        Id = id, DisplayName = id, ContextWindow = 8192, Enabled = enabled, IsDefault = isDefault,
        Visibility = v, SortOrder = order, SupportsTools = tools, UpdatedAt = DateTime.UtcNow,
    };

    [DockerFact]
    public async Task Load_ReturnsEnabledModelsInOrder_WithDefaultAndAdminFlag()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        db.Catalog.AddRange(
            Row("b", order: 1, v: ModelVisibility.AdminsOnly, tools: true),
            Row("a", order: 0, isDefault: true),
            Row("off", enabled: false, order: 2));
        await db.SaveChangesAsync();

        var snapshot = await new ModelSnapshotLoader(db).LoadAsync(default);

        Assert.NotNull(snapshot);
        Assert.Equal("a", snapshot.DefaultModelId);
        Assert.Equal(["a", "b"], snapshot.Models.Select(m => m.Id));
        Assert.False(snapshot.Models[0].AdminOnly);
        Assert.True(snapshot.Models[1].AdminOnly);
        Assert.True(snapshot.Models[1].SupportsTools);
    }

    [DockerFact]
    public async Task Load_WithoutAnEnabledDefault_ReturnsNull()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        db.Catalog.Add(Row("a", enabled: false, isDefault: true));
        await db.SaveChangesAsync();

        Assert.Null(await new ModelSnapshotLoader(db).LoadAsync(default));
    }
}
