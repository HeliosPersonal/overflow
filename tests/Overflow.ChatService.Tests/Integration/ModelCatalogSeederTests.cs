using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class ModelCatalogSeederTests(PostgresFixture pg)
{
    private static ChatModelsOptions Seed() => new()
    {
        Default = "a",
        Models =
        [
            new ChatModelOptions { Id = "a", Provider = "ollama", DisplayName = "A", ContextWindow = 8192 },
            new ChatModelOptions { Id = "b", Provider = "ollama", DisplayName = "B", ContextWindow = 16384, SupportsTools = true, AdminOnly = true },
        ],
    };

    [DockerFact]
    public async Task Seed_FillsAnEmptyCatalog_WithTheConfiguredDefault()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);

        await ModelCatalogSeeder.SeedAsync(db, Seed(), TimeProvider.System, default);

        var rows = await db.Catalog.AsNoTracking().OrderBy(m => m.SortOrder).ToListAsync();
        Assert.Equal(["a", "b"], rows.Select(m => m.Id));
        Assert.Equal(["a"], rows.Where(m => m.IsDefault).Select(m => m.Id));
        Assert.Equal(Overflow.ChatService.Models.ModelVisibility.AdminsOnly, rows[1].Visibility);
        Assert.True(rows[1].SupportsTools);
        Assert.All(rows, m => Assert.Equal("seed", m.UpdatedBy));
    }

    [DockerFact]
    public async Task Seed_IsIdempotent_AndNeverOverwritesAdminChanges()
    {
        await using var db = pg.CreateModelsDbContext();
        await ModelsTestData.ResetAsync(db);
        await ModelCatalogSeeder.SeedAsync(db, Seed(), TimeProvider.System, default);
        await db.Catalog.Where(m => m.Id == "a").ExecuteUpdateAsync(s => s.SetProperty(m => m.DisplayName, "Renamed by admin"));

        await using var again = pg.CreateModelsDbContext();
        await ModelCatalogSeeder.SeedAsync(again, Seed(), TimeProvider.System, default);

        Assert.Equal(2, await again.Catalog.CountAsync());
        Assert.Equal("Renamed by admin", (await again.Catalog.AsNoTracking().SingleAsync(m => m.Id == "a")).DisplayName);
    }
}
