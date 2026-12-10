namespace Overflow.StatsService.Models;

/// <summary>Records that a one-time statistics data migration ran (see <c>ChatStatsSlotMigration</c>).</summary>
public class StatsSchemaMarker
{
    public required string Id { get; set; }
    public DateTime AppliedAtUtc { get; set; }
}
