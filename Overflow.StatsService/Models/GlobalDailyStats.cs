namespace Overflow.StatsService.Models;

/// <summary>Id = <c>yyyy-MM-dd</c>. No personal data; kept after user deletion.</summary>
public class GlobalDailyStats
{
    public required string Id { get; set; }
    public DateOnly Date { get; set; }
    public int Messages { get; set; }
    public int TopicsCreated { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }
}
