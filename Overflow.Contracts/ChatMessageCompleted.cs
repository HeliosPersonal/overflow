namespace Overflow.Contracts;

/// <summary>Published once per assistant generation, whatever its outcome.</summary>
public record ChatMessageCompleted(
    Guid MessageId,
    Guid TopicId,
    string UserId,
    string ModelId,
    ChatMessageStatus Status,
    int PromptTokens,
    int CompletionTokens,
    bool TokensEstimated,
    int LatencyMs,
    int? TtftMs,
    bool IsRegenerate,
    bool IsFirstExchange,
    DateTime Completed);
