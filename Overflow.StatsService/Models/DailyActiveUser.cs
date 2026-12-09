namespace Overflow.StatsService.Models;

/// <summary>Id = <c>yyyy-MM-dd:userId</c>. DAU for a date = number of these documents.</summary>
public class DailyActiveUser
{
    public required string Id { get; set; }
    public required string UserId { get; set; }
    public DateOnly Date { get; set; }
}
