namespace Overflow.StatsService.Models;

/// <summary>Id = <c>yyyy-MM-dd:slot:userId</c>. DAU for a local day = distinct users across the slots of that day.</summary>
public class DailyActiveUser : ISlotted
{
    public required string Id { get; set; }
    public required string UserId { get; set; }
    /// <summary>UTC date of the slot.</summary>
    public DateOnly Date { get; set; }
    /// <summary>15-minute slot of the UTC day, 0..95 (see <see cref="ChatStatsIds.SlotOf"/>).</summary>
    public int Slot { get; set; }
}
