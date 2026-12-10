namespace Overflow.StatsService.Models;

/// <summary>Id = <c>userId:yyyy-MM-dd:slot</c> (one document per 15-minute UTC slot). Messages = assistant replies that were Completed or Stopped.</summary>
public class UserDailyChatStats : ISlotted
{
    public required string Id { get; set; }
    public required string UserId { get; set; }
    /// <summary>UTC date of the slot.</summary>
    public DateOnly Date { get; set; }
    /// <summary>15-minute slot of the UTC day, 0..95 (see <see cref="ChatStatsIds.SlotOf"/>).</summary>
    public int Slot { get; set; }
    public int Messages { get; set; }
    public int TopicsCreated { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }

    /// <summary>modelId → reply count (non-failed replies only).</summary>
    public Dictionary<string, int> ByModel { get; set; } = new();
}
