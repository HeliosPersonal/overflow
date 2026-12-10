namespace Overflow.StatsService.Models;

/// <summary>
/// Idempotency marker: Id = the Wolverine envelope id of a consumed chat event. Inserted in the same Marten
/// transaction as the event append, so a redelivered message hits a duplicate key and is skipped.
/// </summary>
public class ProcessedMessage
{
    public required string Id { get; set; }
    public DateTimeOffset ProcessedAt { get; set; }
}
