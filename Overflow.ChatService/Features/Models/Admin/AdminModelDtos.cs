using Overflow.ChatService.Models;

namespace Overflow.ChatService.Features.Models.Admin;

public record AdminModelDto(
    string Id, string DisplayName, string Provider, int ContextWindow, bool SupportsTools, bool Enabled,
    ModelVisibility Visibility, bool IsDefault, int SortOrder, int Revision, string? UpdatedBy, DateTime UpdatedAt)
{
    public static AdminModelDto From(CatalogModel m) => new(
        m.Id, m.DisplayName, m.Provider, m.ContextWindow, m.SupportsTools, m.Enabled,
        m.Visibility, m.IsDefault, m.SortOrder, m.Revision, m.UpdatedBy, m.UpdatedAt);
}

public record CreateModelDto(string Id, string DisplayName, int ContextWindow, bool SupportsTools, bool Enabled, ModelVisibility Visibility);

/// <summary>The id travels in the body: model ids may contain '/' and ':' and cannot be route segments.</summary>
public record UpdateModelDto(string Id, string DisplayName, int ContextWindow, bool SupportsTools, bool Enabled, ModelVisibility Visibility, int Revision);

public record SetDefaultModelDto(string Id);
