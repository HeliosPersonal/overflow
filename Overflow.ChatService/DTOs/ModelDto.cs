namespace Overflow.ChatService.DTOs;

public record ModelDto(string Id, string DisplayName, string Provider, int ContextWindow, bool IsDefault, bool SupportsTools);
