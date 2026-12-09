using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Catalog;

public static class ModelCatalogSeeder
{
    /// <summary>Copies the configured seed models into an EMPTY catalog. Never touches a non-empty catalog.</summary>
    public static async Task SeedAsync(ModelsDbContext db, ChatModelsOptions seed, TimeProvider time, CancellationToken ct)
    {
        if (await db.Catalog.AnyAsync(ct))
        {
            return;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var order = 0;
        foreach (var m in seed.Models)
        {
            db.Catalog.Add(new CatalogModel
            {
                Id = m.Id,
                DisplayName = m.DisplayName,
                Provider = m.Provider,
                ContextWindow = m.ContextWindow,
                SupportsTools = m.SupportsTools,
                Enabled = true,
                Visibility = m.AdminOnly ? ModelVisibility.AdminsOnly : ModelVisibility.All,
                IsDefault = m.Id == seed.Default,
                SortOrder = order++,
                UpdatedBy = "seed",
                UpdatedAt = now,
            });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The other environment seeded at the same moment; the catalog is filled either way.
            db.ChangeTracker.Clear();
        }
    }
}
