namespace Overflow.StatsService.Models;

/// <summary>Id = <c>userId:yyyy-MM-dd</c>. Messages = assistant replies that were Completed or Stopped.</summary>
public class UserDailyChatStats
{
    public required string Id { get; set; }
    public required string UserId { get; set; }
    public DateOnly Date { get; set; }
    public int Messages { get; set; }
    public int TopicsCreated { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }

    /// <summary>modelId → reply count (non-failed replies only).</summary>
    public Dictionary<string, int> ByModel { get; set; } = new();
}
