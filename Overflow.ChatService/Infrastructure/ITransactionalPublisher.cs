using Microsoft.EntityFrameworkCore;

namespace Overflow.ChatService.Infrastructure;

/// <summary>Saves pending EF changes and publishes integration events in one transaction (outbox).</summary>
public interface ITransactionalPublisher
{
    Task SaveAndPublishAsync(DbContext db, IReadOnlyCollection<object> events, CancellationToken ct);
}
