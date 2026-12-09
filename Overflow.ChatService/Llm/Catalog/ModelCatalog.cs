using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Catalog;

/// <summary>All catalog writes and the rules around them (default model, visibility, optimistic concurrency).</summary>
public sealed class ModelCatalog(ModelsDbContext db, IOptions<ChatServiceOptions> chat, TimeProvider time)
{
    /// <summary>True only for optimistic-concurrency and unique-violation failures; other database errors must propagate.</summary>
    internal static bool IsConflict(DbUpdateException ex) =>
        ex is DbUpdateConcurrencyException
        || ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation };

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public Task<List<CatalogModel>> ListAsync(CancellationToken ct) =>
        db.Catalog.AsNoTracking().OrderBy(m => m.SortOrder).ThenBy(m => m.DisplayName).ToListAsync(ct);

    public async Task<Result<CatalogModel, ChatError>> CreateAsync(ModelInput input, string userId, CancellationToken ct)
    {
        if (ModelRules.Validate(input, chat.Value.ReserveTokens) is { } invalid)
        {
            return invalid;
        }

        if (await db.Catalog.AnyAsync(m => m.Id == input.Id, ct))
        {
            return DomainErrors.ModelExists;
        }

        var hasDefault = await db.Catalog.AnyAsync(m => m.IsDefault, ct);
        if (!hasDefault && (!input.Enabled || input.Visibility != ModelVisibility.All))
        {
            return DomainErrors.ModelInvalid("The first model becomes the default, so it must be enabled and visible to everyone.");
        }

        var nextOrder = (await db.Catalog.MaxAsync(m => (int?)m.SortOrder, ct) ?? -1) + 1;
        var model = new CatalogModel
        {
            Id = input.Id,
            DisplayName = input.DisplayName.Trim(),
            Provider = "ollama",
            ContextWindow = input.ContextWindow,
            SupportsTools = input.SupportsTools,
            Enabled = input.Enabled,
            Visibility = input.Visibility,
            IsDefault = !hasDefault,
            SortOrder = nextOrder,
            UpdatedBy = userId,
            UpdatedAt = Now,
        };
        db.Catalog.Add(model);
        return await SaveAsync(model, ct);
    }

    public async Task<Result<CatalogModel, ChatError>> UpdateAsync(
        string id, ModelInput input, int revision, string userId, CancellationToken ct)
    {
        if (!string.Equals(id, input.Id, StringComparison.Ordinal))
        {
            return DomainErrors.ModelInvalid("Model id cannot be changed.");
        }

        if (ModelRules.Validate(input, chat.Value.ReserveTokens) is { } invalid)
        {
            return invalid;
        }

        var model = await db.Catalog.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (model is null)
        {
            return DomainErrors.ModelNotFound;
        }

        if (model.Revision != revision)
        {
            return DomainErrors.ModelConflict;
        }

        if (model.IsDefault && (!input.Enabled || input.Visibility != ModelVisibility.All))
        {
            return DomainErrors.ModelIsDefault;
        }

        model.DisplayName = input.DisplayName.Trim();
        model.ContextWindow = input.ContextWindow;
        model.SupportsTools = input.SupportsTools;
        model.Enabled = input.Enabled;
        model.Visibility = input.Visibility;
        Touch(model, userId);
        return await SaveAsync(model, ct);
    }

    public async Task<Result<CatalogModel, ChatError>> SetDefaultAsync(string id, string userId, CancellationToken ct)
    {
        var model = await db.Catalog.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (model is null)
        {
            return DomainErrors.ModelNotFound;
        }

        if (!model.Enabled || model.Visibility != ModelVisibility.All)
        {
            return DomainErrors.ModelDefaultInvalid;
        }

        if (model.IsDefault)
        {
            return model;
        }

        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            // The partial unique index allows one default: clear the old one first (and bump its revision).
            await db.Catalog.Where(m => m.IsDefault).ExecuteUpdateAsync(s => s
                .SetProperty(m => m.IsDefault, false)
                .SetProperty(m => m.Revision, m => m.Revision + 1), ct);
            model.IsDefault = true;
            Touch(model, userId);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return model;
        }
        catch (DbUpdateException ex) when (IsConflict(ex))
        {
            return DomainErrors.ModelConflict;
        }
    }

    public async Task<UnitResult<ChatError>> DeleteAsync(string id, CancellationToken ct)
    {
        var model = await db.Catalog.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (model is null)
        {
            return DomainErrors.ModelNotFound;
        }

        if (model.IsDefault)
        {
            return DomainErrors.ModelIsDefault;
        }

        db.Catalog.Remove(model);
        try
        {
            await db.SaveChangesAsync(ct);
            return UnitResult.Success<ChatError>();
        }
        catch (DbUpdateException ex) when (IsConflict(ex))
        {
            return DomainErrors.ModelConflict;
        }
    }

    private void Touch(CatalogModel model, string userId)
    {
        model.Revision++;
        model.UpdatedBy = userId;
        model.UpdatedAt = Now;
    }

    private async Task<Result<CatalogModel, ChatError>> SaveAsync(CatalogModel model, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return model;
        }
        catch (DbUpdateException ex) when (IsConflict(ex))
        {
            // Concurrent write (including DbUpdateConcurrencyException) or a second default racing in.
            return DomainErrors.ModelConflict;
        }
    }
}
