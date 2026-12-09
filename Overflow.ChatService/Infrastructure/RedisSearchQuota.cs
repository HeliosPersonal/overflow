using Microsoft.Extensions.Options;
using Overflow.ChatService.Options;
using StackExchange.Redis;

namespace Overflow.ChatService.Infrastructure;

public sealed class RedisSearchQuota(
    IConnectionMultiplexer redis,
    IOptions<SearchOptions> options,
    RedisKeys keys) : ISearchQuota
{
    // Fixed 24h window starting at the user's first search of the window. Atomic; a denied call is not counted.
    private const string Script = """
        local n = redis.call('INCR', KEYS[1])
        if n == 1 then redis.call('PEXPIRE', KEYS[1], 86400000) end
        if n > tonumber(ARGV[1]) then
          redis.call('DECR', KEYS[1])
          return 0
        end
        return 1
        """;

    public async Task<bool> TryAcquireAsync(string userId, CancellationToken ct)
    {
        var result = await redis.GetDatabase().ScriptEvaluateAsync(
            Script, [keys.SearchDay(userId)], [options.Value.DailyLimit]);
        return (long)result == 1;
    }
}
