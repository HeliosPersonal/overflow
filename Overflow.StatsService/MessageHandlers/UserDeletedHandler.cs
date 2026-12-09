using Marten;
using Overflow.Contracts;
using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.Models;

namespace Overflow.StatsService.MessageHandlers;

public class UserDeletedHandler
{
    public static async Task Handle(UserDeleted message, IDocumentSession session,
        StatsWriteGate gate, ILogger<UserDeletedHandler> logger, CancellationToken ct)
    {
        // Same gate as event intake: cleanup must not interleave with a projection's read-modify-write of these docs.
        await using var _ = await gate.AcquireAsync(ct);

        // Personal chat statistics: per-user daily docs + DAU markers, and the user's event stream.
        // ModelDailyStats / GlobalDailyStats hold no personal data and are kept.
        session.DeleteWhere<UserDailyChatStats>(x => x.UserId == message.UserId);
        session.DeleteWhere<DailyActiveUser>(x => x.UserId == message.UserId);
        session.Events.ArchiveStream(message.UserId);
        await session.SaveChangesAsync(ct);

        logger.LogInformation("UserDeleted cleanup: removed chat statistics and archived stream for {UserId}", message.UserId);
    }
}
