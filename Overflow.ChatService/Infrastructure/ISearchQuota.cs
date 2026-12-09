namespace Overflow.ChatService.Infrastructure;

public interface ISearchQuota
{
    /// <summary>Counts one web search against the user's daily budget; false when the budget is used up.</summary>
    Task<bool> TryAcquireAsync(string userId, CancellationToken ct);
}
