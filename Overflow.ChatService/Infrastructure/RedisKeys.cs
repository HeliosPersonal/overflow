namespace Overflow.ChatService.Infrastructure;

/// <summary>Environment-prefixed keys so staging and production never collide on the shared Redis.</summary>
public sealed class RedisKeys(IHostEnvironment env)
{
    private readonly string _prefix = $"{env.EnvironmentName.ToLowerInvariant()}:chat:";

    public string MinuteWindow(string userId) => $"{_prefix}rl:min:{userId}";
    public string DayWindow(string userId) => $"{_prefix}rl:day:{userId}";
    public string GenerationLock(string userId) => $"{_prefix}lock:{userId}";
    public string SearchDay(string userId) => $"{_prefix}search:day:{userId}";
}
