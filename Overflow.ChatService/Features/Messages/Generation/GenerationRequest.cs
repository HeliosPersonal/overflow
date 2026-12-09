using Microsoft.Extensions.AI;

namespace Overflow.ChatService.Features.Messages.Generation;

public sealed record GenerationRequest(
    Guid TopicId,
    string UserId,
    string ModelId,
    Guid UserMessageId,
    bool IsRegenerate,
    bool IsFirstExchange,
    IReadOnlyList<ChatMessage> Context);
