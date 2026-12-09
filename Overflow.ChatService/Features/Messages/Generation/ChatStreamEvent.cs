namespace Overflow.ChatService.Features.Messages.Generation;

/// <summary>One SSE frame: <see cref="Event"/> becomes the SSE event name, <see cref="Data"/> the JSON payload.</summary>
public sealed record ChatStreamEvent(string Event, object Data)
{
    public static ChatStreamEvent Start(Guid userMessageId, Guid assistantMessageId, string modelId) =>
        new("start", new StartData(userMessageId, assistantMessageId, modelId));

    public static ChatStreamEvent Delta(string text) => new("delta", new DeltaData(text));

    public static ChatStreamEvent Done(int promptTokens, int completionTokens, bool estimated, int latencyMs, int? ttftMs) =>
        new("done", new DoneData(new UsageData(promptTokens, completionTokens, estimated), latencyMs, ttftMs));

    public static ChatStreamEvent Error(string code, string message) => new("error", new ErrorData(code, message));
}

public sealed record StartData(Guid UserMessageId, Guid AssistantMessageId, string ModelId);
public sealed record DeltaData(string Text);
public sealed record UsageData(int PromptTokens, int CompletionTokens, bool Estimated);
public sealed record DoneData(UsageData Usage, int LatencyMs, int? TtftMs);
public sealed record ErrorData(string Code, string Message);
