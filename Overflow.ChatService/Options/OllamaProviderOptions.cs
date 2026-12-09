using System.ComponentModel.DataAnnotations;

namespace Overflow.ChatService.Options;

public sealed class OllamaProviderOptions
{
    public const string SectionName = "ChatProviders:Ollama";

    [Required, Url] public string Url { get; set; } = "";
}
