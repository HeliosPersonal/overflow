using System.Text.RegularExpressions;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Llm.Catalog;

public sealed record ModelInput(
    string Id, string DisplayName, int ContextWindow, bool SupportsTools, bool Enabled, ModelVisibility Visibility);

public static partial class ModelRules
{
    public const int MinContextWindow = 512;
    public const int MaxContextWindow = 2_000_000;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/-]{0,99}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    /// <summary>Field-level validation shared by create and update. Returns null when the input is valid.</summary>
    public static ChatError? Validate(ModelInput input, int reserveTokens)
    {
        if (!IsValidId(input.Id))
        {
            return DomainErrors.ModelInvalid("Model id may contain letters, digits and . _ : / - (1-100 characters, starting with a letter or digit).");
        }

        var name = input.DisplayName?.Trim() ?? "";
        if (name.Length is 0 or > 100)
        {
            return DomainErrors.ModelInvalid("Display name must be 1-100 characters.");
        }

        if (input.ContextWindow is < MinContextWindow or > MaxContextWindow)
        {
            return DomainErrors.ModelInvalid($"Context window must be between {MinContextWindow} and {MaxContextWindow}.");
        }

        if (input.ContextWindow <= reserveTokens)
        {
            return DomainErrors.ModelInvalid($"Context window must be larger than the reserved output budget ({reserveTokens} tokens).");
        }

        return null;
    }
}
