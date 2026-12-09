namespace Overflow.ChatService.Infrastructure;

public readonly record struct RateLimitDecision(bool Allowed, TimeSpan RetryAfter);

public interface IRateLimiter
{
    /// <summary>Counts one message against the user's minute and day windows if both have room.</summary>
    Task<RateLimitDecision> TryAcquireAsync(string userId, CancellationToken ct);
}
