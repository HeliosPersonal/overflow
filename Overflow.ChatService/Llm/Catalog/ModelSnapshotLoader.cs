using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Catalog;

public interface IModelSnapshotLoader
{
    /// <summary>Returns the current catalog snapshot, or null when there is no enabled default model (keep the previous snapshot).</summary>
    Task<ModelSnapshot?> LoadAsync(CancellationToken ct);
}

public sealed class ModelSnapshotLoader(ModelsDbContext db) : IModelSnapshotLoader
{
    public async Task<ModelSnapshot?> LoadAsync(CancellationToken ct)
    {
        var rows = await db.Catalog.AsNoTracking()
            .Where(m => m.Enabled)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.DisplayName)
            .ToListAsync(ct);

        var defaultModel = rows.FirstOrDefault(m => m.IsDefault);
        return defaultModel is null
            ? null
            : new ModelSnapshot([.. rows.Select(ToOptions)], defaultModel.Id);
    }

    private static ChatModelOptions ToOptions(CatalogModel m) => new()
    {
        Id = m.Id,
        Provider = m.Provider,
        DisplayName = m.DisplayName,
        ContextWindow = m.ContextWindow,
        SupportsTools = m.SupportsTools,
        AdminOnly = m.Visibility == ModelVisibility.AdminsOnly,
    };
}
