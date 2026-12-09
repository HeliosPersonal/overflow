using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace Overflow.ChatService.Infrastructure;

public sealed class WolverineTransactionalPublisher(IDbContextOutbox outbox) : ITransactionalPublisher
{
    public async Task SaveAndPublishAsync(DbContext db, IReadOnlyCollection<object> events, CancellationToken ct)
    {
        outbox.Enroll(db);
        foreach (var @event in events)
        {
            await outbox.PublishAsync(@event);
        }

        await outbox.SaveChangesAndFlushMessagesAsync(ct);
    }
}
