using System.ComponentModel.DataAnnotations;

namespace Overflow.ChatService.Options;

public sealed class ChatServiceOptions
{
    public const string SectionName = "Chat";

    [Range(1, 200_000)] public int MaxMessageChars { get; set; } = 16_000;
    [Range(0, 100_000)] public int ReserveTokens { get; set; } = 2048;
    [Range(16, 32_000)] public int MaxOutputTokens { get; set; } = 2048;
    [Range(1, 600)] public int TtftTimeoutSeconds { get; set; } = 60;
    [Range(1, 3600)] public int TotalTimeoutSeconds { get; set; } = 300;
    [Range(1, 10_000)] public int MessagesPerMinute { get; set; } = 20;
    [Range(1, 100_000)] public int MessagesPerDay { get; set; } = 500;
    [Range(1, 1_000_000)] public int MaxTopicsPerUser { get; set; } = 500;
    [Required] public string SystemPrompt { get; set; } = "You are a helpful assistant.";
}
