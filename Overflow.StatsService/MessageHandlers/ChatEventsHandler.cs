using Marten;
using Overflow.Contracts;
using Overflow.StatsService.Infrastructure;

namespace Overflow.StatsService.MessageHandlers;

/// <summary>
/// Appends chat events to the user's Marten stream (stream id = userId). The inline <c>ChatStatsProjection</c>
/// updates the daily documents in the same transaction; <see cref="StatsWriteGate"/> prevents lost updates.
/// </summary>
public class ChatEventsHandler
{
    public static Task Handle(ChatMessageCompleted message, IDocumentSession session, StatsWriteGate gate, CancellationToken ct) =>
        AppendAsync(message.UserId, message, session, gate, ct);

    public static Task Handle(ChatTopicCreated message, IDocumentSession session, StatsWriteGate gate, CancellationToken ct) =>
        AppendAsync(message.UserId, message, session, gate, ct);

    public static Task Handle(ChatTopicDeleted message, IDocumentSession session, StatsWriteGate gate, CancellationToken ct) =>
        AppendAsync(message.UserId, message, session, gate, ct);

    public static Task Handle(ChatMessageRated message, IDocumentSession session, StatsWriteGate gate, CancellationToken ct) =>
        AppendAsync(message.UserId, message, session, gate, ct);

    private static async Task AppendAsync(string userId, object message, IDocumentSession session, StatsWriteGate gate,
        CancellationToken ct)
    {
        await using var _ = await gate.AcquireAsync(ct);
        session.Events.Append(userId, message);
        await session.SaveChangesAsync(ct);
    }
}
