namespace Overflow.StatsService.Models;

/// <summary>Id = <c>yyyy-MM-dd:slot</c> (one document per 15-minute UTC slot). No personal data; kept after user deletion.</summary>
public class GlobalDailyStats : ISlotted
{
    public required string Id { get; set; }
    /// <summary>UTC date of the slot.</summary>
    public DateOnly Date { get; set; }
    /// <summary>15-minute slot of the UTC day, 0..95 (see <see cref="ChatStatsIds.SlotOf"/>).</summary>
    public int Slot { get; set; }
    public int Messages { get; set; }
    public int TopicsCreated { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }
}
