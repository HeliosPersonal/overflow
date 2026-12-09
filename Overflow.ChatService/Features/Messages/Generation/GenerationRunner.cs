using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.Contracts;

namespace Overflow.ChatService.Features.Messages.Generation;

public sealed class GenerationRunner(
    ChatDbContext db,
    IModelRegistry models,
    ITransactionalPublisher publisher,
    IOptions<ChatServiceOptions> options,
    TimeProvider time,
    ILogger<GenerationRunner> logger)
{
    /// <summary>
    /// Streams one assistant reply. Always persists the outcome (completed / stopped / failed) and publishes
    /// <see cref="ChatMessageCompleted"/>; releases <paramref name="lease"/> when the stream ends.
    /// Cancelling <paramref name="ct"/> means the client went away (status = stopped).
    /// </summary>
    public async IAsyncEnumerable<ChatStreamEvent> RunAsync(
        GenerationRequest request,
        IAsyncDisposable lease,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await using var leaseScope = lease;
        var opts = options.Value;
        var assistantId = Guid.CreateVersion7();

        yield return ChatStreamEvent.Start(request.UserMessageId, assistantId, request.ModelId);

        var started = time.GetTimestamp();
        long? firstTokenAt = null;
        var text = new StringBuilder();
        UsageDetails? usage = null;
        var status = ChatMessageStatus.Completed;
        string? errorCode = null;
        string? errorMessage = null;
        var persisted = false;
        var toolCalls = new ToolCallTracker();

        using var ttftCts = new CancellationTokenSource(TimeSpan.FromSeconds(opts.TtftTimeoutSeconds), time);
        using var totalCts = new CancellationTokenSource(TimeSpan.FromSeconds(opts.TotalTimeoutSeconds), time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, ttftCts.Token, totalCts.Token);

        try
        {
            IChatClient? client = null;
            ChatOptions? chatOptions = null;
            try
            {
                client = models.GetClient(request.ModelId);
                chatOptions = models.CreateOptions(request.ModelId, opts.MaxOutputTokens);
                if (request.Search is not null)
                {
                    chatOptions.Tools = [request.Search.Tool];
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not create client for topic {TopicId} with model {ModelId}",
                    request.TopicId, request.ModelId);
                client = null;
                status = ChatMessageStatus.Failed;
                errorCode = "provider_error";
                errorMessage = "The model is unavailable. Try again later.";
            }

            await using var stream = client?
                .GetStreamingResponseAsync(request.Context, chatOptions, linked.Token)
                .GetAsyncEnumerator(linked.Token);

            while (stream is not null)
            {
                string? delta;
                var toolEvents = new List<ChatStreamEvent>();
                try
                {
                    if (!await stream.MoveNextAsync())
                    {
                        break;
                    }

                    foreach (var content in stream.Current.Contents)
                    {
                        switch (content)
                        {
                            case UsageContent u:
                                // One usage chunk per model pass; a tool round has several.
                                usage = Accumulate(usage, u.Details);
                                break;
                            case FunctionCallContent call:
                                // A tool round delays the first token (search + a second model pass).
                                ttftCts.CancelAfter(Timeout.InfiniteTimeSpan);
                                toolEvents.Add(ChatStreamEvent.ToolStart(toolCalls.Start(call.CallId), call.Name, QueryOf(call)));
                                break;
                            case FunctionResultContent result:
                                // Every tool_start needs exactly one tool_end; a result with no recorded search
                                // (unknown tool, unbindable arguments) is a failed call with no sources.
                                var (eventId, ordinal) = toolCalls.Finish(result.CallId);
                                // The second model pass starts now: its first token is bound by the TTFT timeout again.
                                ttftCts.CancelAfter(TimeSpan.FromSeconds(opts.TtftTimeoutSeconds));
                                toolEvents.Add(request.Search is { } search && search.TryGetCallById(result.CallId, ordinal, out var finished)
                                    ? ChatStreamEvent.ToolEnd(eventId, finished.Results, finished.Failed)
                                    : ChatStreamEvent.ToolEnd(eventId, [], failed: true));

                                break;
                        }
                    }

                    delta = stream.Current.Text;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    status = ChatMessageStatus.Stopped;
                    break;
                }
                catch (OperationCanceledException)
                {
                    status = ChatMessageStatus.Failed;
                    errorCode = "timeout";
                    errorMessage = "The model took too long to respond.";
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Generation failed for topic {TopicId} with model {ModelId}",
                        request.TopicId, request.ModelId);
                    status = ChatMessageStatus.Failed;
                    errorCode = "provider_error";
                    errorMessage = "The model is unavailable. Try again later.";
                    break;
                }

                foreach (var toolEvent in toolEvents)
                {
                    yield return toolEvent;
                }

                if (string.IsNullOrEmpty(delta))
                {
                    continue;
                }

                // Any text means the model is alive; disarm the (possibly re-armed) TTFT timer.
                ttftCts.CancelAfter(Timeout.InfiniteTimeSpan);
                firstTokenAt ??= time.GetTimestamp();

                text.Append(delta);
                yield return ChatStreamEvent.Delta(delta);
            }

            var finalContent = text.ToString();
            if (status == ChatMessageStatus.Completed && finalContent.Length == 0)
            {
                status = ChatMessageStatus.Failed;
                errorCode = "empty_response";
                errorMessage = "The model returned an empty response.";
            }

            persisted = true;
            var outcome = await PersistAsync(request, assistantId, finalContent, status, usage, started, firstTokenAt);

            switch (status)
            {
                case ChatMessageStatus.Stopped:
                    yield break;
                case ChatMessageStatus.Failed:
                    yield return ChatStreamEvent.Error(errorCode!, errorMessage!);
                    yield break;
                default:
                    if (outcome is { } o)
                    {
                        yield return ChatStreamEvent.Done(o.PromptTokens, o.CompletionTokens, o.Estimated, o.LatencyMs, o.TtftMs);
                    }
                    else
                    {
                        yield return ChatStreamEvent.Error("topic_deleted", "This chat was deleted while the reply was generated.");
                    }

                    break;
            }
        }
        finally
        {
            // The consumer stopped enumerating mid-stream (client disconnect surfaces as a failed SSE write, which
            // disposes the iterator at the last yield): the finalisation above never ran. Persist what we have as
            // "stopped" so the partial reply and the ChatMessageCompleted event are not lost.
            if (!persisted)
            {
                await PersistAsync(request, assistantId, text.ToString(), ChatMessageStatus.Stopped, usage, started, firstTokenAt);
            }
        }
    }

    /// <summary>
    /// Owns the ids sent to the client in tool_start/tool_end. Provider call ids are not trustworthy (OllamaSharp may
    /// yield empty ones, other providers duplicates), so every call gets a runner-generated unique non-empty id.
    /// A result is paired with the oldest unfinished call carrying the same provider id (FIFO); calls without a
    /// provider id share one FIFO queue, i.e. they pair positionally. A result that matches no open call (should not
    /// happen) still gets a fresh id so the event stays well-formed.
    /// </summary>
    private sealed class ToolCallTracker
    {
        private readonly Dictionary<string, Queue<string>> _open = [];
        private readonly Dictionary<string, int> _finished = [];
        private int _next;

        public string Start(string? providerId)
        {
            var key = providerId ?? "";
            var id = $"tool-{++_next}";
            if (!_open.TryGetValue(key, out var queue))
            {
                _open[key] = queue = new Queue<string>();
            }

            queue.Enqueue(id);
            return id;
        }

        /// <summary>Returns our id and the zero-based ordinal of this result among results sharing its provider id.</summary>
        public (string Id, int Ordinal) Finish(string? providerId)
        {
            var key = providerId ?? "";
            var ordinal = _finished.GetValueOrDefault(key);
            _finished[key] = ordinal + 1;
            var id = _open.TryGetValue(key, out var queue) && queue.TryDequeue(out var open) ? open : $"tool-{++_next}";
            return (id, ordinal);
        }
    }

    private static UsageDetails Accumulate(UsageDetails? total, UsageDetails next) => new()
    {
        InputTokenCount = Sum(total?.InputTokenCount, next.InputTokenCount),
        OutputTokenCount = Sum(total?.OutputTokenCount, next.OutputTokenCount),
    };

    private static long? Sum(long? a, long? b) => a is null ? b : b is null ? a : a + b;

    private static string QueryOf(FunctionCallContent call) =>
        call.Arguments is not null && call.Arguments.TryGetValue("query", out var q) ? q?.ToString() ?? "" : "";

    private readonly record struct Outcome(int PromptTokens, int CompletionTokens, bool Estimated, int LatencyMs, int? TtftMs);

    /// <summary>Atomically stores the assistant message (if any text) and publishes ChatMessageCompleted. Never uses the request token.</summary>
    private async Task<Outcome?> PersistAsync(GenerationRequest request, Guid assistantId, string content,
        ChatMessageStatus status, UsageDetails? usage, long started, long? firstTokenAt)
    {
        var latencyMs = (int)time.GetElapsedTime(started).TotalMilliseconds;
        int? ttftMs = firstTokenAt is { } first ? (int)time.GetElapsedTime(started, first).TotalMilliseconds : null;
        var estimated = usage?.InputTokenCount is null || usage.OutputTokenCount is null;
        var promptTokens = (int)(usage?.InputTokenCount ?? request.Context.Sum(m => TokenEstimator.Estimate(m.Text)));
        var completionTokens = (int)(usage?.OutputTokenCount ?? TokenEstimator.Estimate(content));
        var now = time.GetUtcNow().UtcDateTime;

        var topic = await db.Topics.FirstOrDefaultAsync(t => t.Id == request.TopicId, CancellationToken.None);
        if (topic is null)
        {
            logger.LogInformation("Topic {TopicId} was deleted during generation; reply discarded", request.TopicId);
            return null;
        }

        List<MessageSource>? sources = null;
        List<string>? queries = null;
        if (request.Search is { Calls.Count: > 0 } search)
        {
            queries = [.. search.Calls.Select(c => c.Query)];
            if (search.Sources.Count > 0)
            {
                sources = [.. search.Sources.Select(s => new MessageSource { Title = s.Title, Url = s.Url, Snippet = s.Snippet })];
            }
        }

        topic.UpdatedAt = now;
        if (content.Length > 0)
        {
            db.Messages.Add(new Message
            {
                Id = assistantId,
                TopicId = request.TopicId,
                Role = MessageRole.Assistant,
                Content = content,
                ModelId = request.ModelId,
                Status = status,
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens,
                TokensEstimated = estimated,
                LatencyMs = latencyMs,
                TtftMs = ttftMs,
                ParentMessageId = request.UserMessageId,
                Sources = sources,
                SearchQueries = queries,
                CreatedAt = now,
            });
        }

        await publisher.SaveAndPublishAsync(db,
        [
            new ChatMessageCompleted(assistantId, request.TopicId, request.UserId, request.ModelId, status,
                promptTokens, completionTokens, estimated, latencyMs, ttftMs,
                request.IsRegenerate, request.IsFirstExchange, now),
        ], CancellationToken.None);

        return new Outcome(promptTokens, completionTokens, estimated, latencyMs, ttftMs);
    }
}
