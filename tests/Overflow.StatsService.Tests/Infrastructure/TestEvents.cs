using Microsoft.Extensions.Logging.Abstractions;
using Overflow.Contracts;
using Overflow.StatsService.MessageHandlers;
using Wolverine;

namespace Overflow.StatsService.Tests.Infrastructure;

/// <summary>Builders for chat events with sensible defaults (UTC 2031-01-05 10:00).</summary>
public static class TestEvents
{
    public static readonly DateTime DefaultAt = new(2031, 1, 5, 10, 0, 0, DateTimeKind.Utc);

    public static Envelope NewEnvelope() => new() { Id = Guid.NewGuid() };

    public static readonly NullLogger<ChatEventsHandler> IntakeLogger = NullLogger<ChatEventsHandler>.Instance;

    public static ChatMessageCompleted Completed(
        string user = "u1", string model = "m1",
        ChatMessageStatus status = ChatMessageStatus.Completed,
        int prompt = 10, int completion = 20, int latencyMs = 1200, int? ttftMs = 300,
        DateTime? at = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), user, model, status, prompt, completion,
            TokensEstimated: false, latencyMs, ttftMs, IsRegenerate: false, IsFirstExchange: false,
            at ?? DefaultAt);

    public static ChatMessageRated Rated(
        ChatRating? previous, ChatRating? current, string user = "u1", string model = "m1", DateTime? at = null) =>
        new(Guid.NewGuid(), user, model, previous, current, at ?? DefaultAt);

    public static ChatTopicCreated TopicCreated(string user = "u1", string model = "m1", DateTime? at = null) =>
        new(Guid.NewGuid(), user, model, at ?? DefaultAt);

    public static ChatTopicDeleted TopicDeleted(string user = "u1", DateTime? at = null) =>
        new(Guid.NewGuid(), user, at ?? DefaultAt);
}
