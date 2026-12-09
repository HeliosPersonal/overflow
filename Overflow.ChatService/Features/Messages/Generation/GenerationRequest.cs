using Microsoft.Extensions.AI;
using Overflow.ChatService.Llm.Search;

namespace Overflow.ChatService.Features.Messages.Generation;

public sealed record GenerationRequest(
    Guid TopicId,
    string UserId,
    string ModelId,
    Guid UserMessageId,
    bool IsRegenerate,
    bool IsFirstExchange,
    IReadOnlyList<ChatMessage> Context,
    SearchSession? Search = null);
