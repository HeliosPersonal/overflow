using Marten;
using JasperFx;
using Overflow.Contracts;
using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.Models;
using Wolverine;

namespace Overflow.StatsService.MessageHandlers;

/// <summary>
/// Appends chat events to the user's Marten stream (stream id = userId). The inline <c>ChatStatsProjection</c>
/// updates the daily documents in the same transaction; <see cref="StatsWriteGate"/> prevents lost updates.
///
/// Idempotent consumption: RabbitMQ is at-least-once, so the same envelope can arrive twice. Each message inserts a
/// <see cref="ProcessedMessage"/> keyed by <see cref="Envelope.Id"/> in the SAME session/transaction as the event; a
/// redelivery violates the key, the whole transaction (event + projections) rolls back and the duplicate is dropped.
/// (Chosen over Wolverine's durable inbox: that needs its own message-store tables and only remembers handled
/// envelopes for a short retention window, whereas this marker lives as long as the stats data.)
/// </summary>
public class ChatEventsHandler
{
    public static Task Handle(ChatMessageCompleted message, Envelope envelope, IDocumentSession session, StatsWriteGate gate,
        ILogger<ChatEventsHandler> logger, CancellationToken ct) =>
        AppendAsync(message.UserId, message, envelope, session, gate, logger, ct);

    public static Task Handle(ChatTopicCreated message, Envelope envelope, IDocumentSession session, StatsWriteGate gate,
        ILogger<ChatEventsHandler> logger, CancellationToken ct) =>
        AppendAsync(message.UserId, message, envelope, session, gate, logger, ct);

    public static Task Handle(ChatTopicDeleted message, Envelope envelope, IDocumentSession session, StatsWriteGate gate,
        ILogger<ChatEventsHandler> logger, CancellationToken ct) =>
        AppendAsync(message.UserId, message, envelope, session, gate, logger, ct);

    public static Task Handle(ChatMessageRated message, Envelope envelope, IDocumentSession session, StatsWriteGate gate,
        ILogger<ChatEventsHandler> logger, CancellationToken ct) =>
        AppendAsync(message.UserId, message, envelope, session, gate, logger, ct);

    private static async Task AppendAsync(string userId, object message, Envelope envelope, IDocumentSession session,
        StatsWriteGate gate, ILogger<ChatEventsHandler> logger, CancellationToken ct)
    {
        await using var _ = await gate.AcquireAsync(ct);
        session.Insert(new ProcessedMessage { Id = envelope.Id.ToString(), ProcessedAt = DateTimeOffset.UtcNow });
        session.Events.Append(userId, message);
        try
        {
            await session.SaveChangesAsync(ct);
        }
        catch (DocumentAlreadyExistsException)
        {
            logger.LogWarning("Duplicate delivery of {MessageType} {EnvelopeId} for {UserId} ignored",
                message.GetType().Name, envelope.Id, userId);
        }
    }
}
