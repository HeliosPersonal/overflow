using Overflow.ChatService.Models;
using Overflow.Contracts;

namespace Overflow.ChatService.DTOs;

public record MessageSourceDto(string Title, string Url, string Snippet);

public record MessageDto(
    Guid Id,
    MessageRole Role,
    string Content,
    string? ModelId,
    ChatMessageStatus Status,
    ChatRating? Rating,
    Guid? ParentMessageId,
    int? PromptTokens,
    int? CompletionTokens,
    DateTime CreatedAt,
    IReadOnlyList<MessageSourceDto>? Sources = null,
    IReadOnlyList<string>? SearchQueries = null);

public record SendMessageDto(string Content, string? ModelId, bool WebSearch = false);

public record RegenerateDto(string? ModelId, bool WebSearch = false);

public record RateMessageDto(ChatRating? Rating);
