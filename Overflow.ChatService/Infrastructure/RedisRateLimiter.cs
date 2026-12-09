using Microsoft.Extensions.Options;
using Overflow.ChatService.Options;
using StackExchange.Redis;

namespace Overflow.ChatService.Infrastructure;

public sealed class RedisRateLimiter(
    IConnectionMultiplexer redis,
    IOptions<ChatServiceOptions> options,
    TimeProvider time,
    RedisKeys keys) : IRateLimiter
{
    private const long DayMs = 86_400_000;

    // Sliding windows as sorted sets (score = epoch ms). Atomic check-and-add.
    private const string Script = """
        local now = tonumber(ARGV[1])
        redis.call('ZREMRANGEBYSCORE', KEYS[1], 0, now - 60000)
        redis.call('ZREMRANGEBYSCORE', KEYS[2], 0, now - 86400000)
        if redis.call('ZCARD', KEYS[1]) >= tonumber(ARGV[3]) then
          local oldest = redis.call('ZRANGE', KEYS[1], 0, 0, 'WITHSCORES')
          return {0, tonumber(oldest[2]) + 60000 - now}
        end
        if redis.call('ZCARD', KEYS[2]) >= tonumber(ARGV[4]) then
          local oldest = redis.call('ZRANGE', KEYS[2], 0, 0, 'WITHSCORES')
          return {0, tonumber(oldest[2]) + 86400000 - now}
        end
        redis.call('ZADD', KEYS[1], now, ARGV[2])
        redis.call('ZADD', KEYS[2], now, ARGV[2])
        redis.call('PEXPIRE', KEYS[1], 60000)
        redis.call('PEXPIRE', KEYS[2], 86400000)
        return {1, 0}
        """;

    public async Task<RateLimitDecision> TryAcquireAsync(string userId, CancellationToken ct)
    {
        var opts = options.Value;
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        var member = $"{now}:{Guid.NewGuid():N}";

        var result = (RedisResult[])(await redis.GetDatabase().ScriptEvaluateAsync(
            Script,
            [keys.MinuteWindow(userId), keys.DayWindow(userId)],
            [now, member, opts.MessagesPerMinute, opts.MessagesPerDay]))!;

        var allowed = (long)result[0] == 1;
        var retryMs = Math.Clamp((long)result[1], 0, DayMs);
        return new RateLimitDecision(allowed, TimeSpan.FromMilliseconds(allowed ? 0 : Math.Max(retryMs, 1)));
    }
}
