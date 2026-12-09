using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Overflow.ChatService.Options;

/// <summary>Seed data only: read once to fill an empty shared catalog. After that the catalog database is the source of truth.</summary>
public sealed class ChatModelsOptions
{
    public const string SectionName = "ChatModelsSeed";

    [Required] public string Default { get; set; } = "";
    [MinLength(1)] public List<ChatModelOptions> Models { get; set; } = [];
}

public sealed class ChatModelOptions
{
    [Required] public string Id { get; set; } = "";
    [Required] public string Provider { get; set; } = "";
    [Required] public string DisplayName { get; set; } = "";
    [Range(512, 2_000_000)] public int ContextWindow { get; set; }
    /// <summary>True when the model reliably supports tool calling (required for web search).</summary>
    public bool SupportsTools { get; set; }
    /// <summary>Visible to admins only (catalog visibility <c>AdminsOnly</c>).</summary>
    public bool AdminOnly { get; set; }
}

public static class ChatProviders
{
    public const string Ollama = "ollama";
    public static readonly IReadOnlySet<string> Supported = new HashSet<string> { Ollama };
}

/// <summary>Cross-options check: the reserved output budget must leave room inside every model's context window.</summary>
public sealed class ChatContextBudgetValidator(IOptions<ChatServiceOptions> chat) : IValidateOptions<ChatModelsOptions>
{
    public ValidateOptionsResult Validate(string? name, ChatModelsOptions options)
    {
        var reserve = chat.Value.ReserveTokens;
        var tooSmall = options.Models.Where(m => reserve >= m.ContextWindow).Select(m => m.Id).ToList();
        return tooSmall.Count > 0
            ? ValidateOptionsResult.Fail(
                $"Chat:ReserveTokens ({reserve}) must be smaller than ContextWindow of model(s): {string.Join(", ", tooSmall)}.")
            : ValidateOptionsResult.Success;
    }
}

public sealed class ChatModelsOptionsValidator : IValidateOptions<ChatModelsOptions>
{
    public ValidateOptionsResult Validate(string? name, ChatModelsOptions options)
    {
        if (options.Models.All(m => m.Id != options.Default))
        {
            return ValidateOptionsResult.Fail($"ChatModels:Default '{options.Default}' is not in ChatModels:Models.");
        }

        var unsupported = options.Models.Where(m => !ChatProviders.Supported.Contains(m.Provider)).Select(m => m.Id).ToList();
        if (unsupported.Count > 0)
        {
            return ValidateOptionsResult.Fail($"Unsupported provider for model(s): {string.Join(", ", unsupported)}.");
        }

        var duplicates = options.Models.GroupBy(m => m.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        return duplicates.Count > 0
            ? ValidateOptionsResult.Fail($"Duplicate model id(s): {string.Join(", ", duplicates)}.")
            : ValidateOptionsResult.Success;
    }
}
