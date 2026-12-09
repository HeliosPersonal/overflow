using Overflow.ChatService.Models;
using Overflow.Contracts;

namespace Overflow.ChatService.DTOs;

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
    DateTime CreatedAt);

public record SendMessageDto(string Content, string? ModelId);

public record RegenerateDto(string? ModelId);

public record RateMessageDto(ChatRating? Rating);
