using Microsoft.Extensions.Options;
using Overflow.ChatService.Options;
using StackExchange.Redis;

namespace Overflow.ChatService.Infrastructure;

public sealed class RedisGenerationLock(
    IConnectionMultiplexer redis,
    IOptions<ChatServiceOptions> options,
    RedisKeys keys) : IGenerationLock
{
    private const string ReleaseScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then
          return redis.call('DEL', KEYS[1])
        end
        return 0
        """;

    public async Task<IAsyncDisposable?> TryAcquireAsync(string userId, CancellationToken ct)
    {
        var key = keys.GenerationLock(userId);
        var token = Guid.NewGuid().ToString("N");
        // TTL slightly above the generation timeout so a crashed pod never blocks a user forever.
        var ttl = TimeSpan.FromSeconds(options.Value.TotalTimeoutSeconds + 30);

        var acquired = await redis.GetDatabase().StringSetAsync(key, token, ttl, When.NotExists);
        return acquired ? new Lease(redis, key, token) : null;
    }

    private sealed class Lease(IConnectionMultiplexer redis, string key, string token) : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            await redis.GetDatabase().ScriptEvaluateAsync(ReleaseScript, [key], [token]);
        }
    }
}
