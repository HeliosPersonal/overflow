using Microsoft.Extensions.Hosting.Internal;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(RedisCollection.Name)]
public class RedisLimitsTests(RedisFixture redis)
{
    private static readonly HostingEnvironment Env = new() { EnvironmentName = "Test" };

    private RedisRateLimiter Limiter(int perMinute, int perDay) => new(
        redis.Redis,
        Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { MessagesPerMinute = perMinute, MessagesPerDay = perDay }),
        TimeProvider.System,
        new RedisKeys(Env));

    [DockerFact]
    public async Task RateLimiter_AllowsUpToMinuteLimit_ThenDeniesWithRetryAfter()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var limiter = Limiter(perMinute: 2, perDay: 100);

        Assert.True((await limiter.TryAcquireAsync(user, default)).Allowed);
        Assert.True((await limiter.TryAcquireAsync(user, default)).Allowed);
        var third = await limiter.TryAcquireAsync(user, default);

        Assert.False(third.Allowed);
        Assert.InRange(third.RetryAfter, TimeSpan.FromMilliseconds(1), TimeSpan.FromMinutes(1));
    }

    [DockerFact]
    public async Task RateLimiter_EnforcesDayLimit()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var limiter = Limiter(perMinute: 100, perDay: 1);

        Assert.True((await limiter.TryAcquireAsync(user, default)).Allowed);
        var second = await limiter.TryAcquireAsync(user, default);

        Assert.False(second.Allowed);
        Assert.True(second.RetryAfter > TimeSpan.FromHours(23));
    }

    [DockerFact]
    public async Task RateLimiter_IsPerUser()
    {
        var limiter = Limiter(perMinute: 1, perDay: 100);
        Assert.True((await limiter.TryAcquireAsync($"a-{Guid.NewGuid():N}", default)).Allowed);
        Assert.True((await limiter.TryAcquireAsync($"b-{Guid.NewGuid():N}", default)).Allowed);
    }

    [DockerFact]
    public async Task GenerationLock_IsExclusive_AndReleasedOnDispose()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var gate = new RedisGenerationLock(redis.Redis,
            Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { TotalTimeoutSeconds = 60 }),
            new RedisKeys(Env));

        var first = await gate.TryAcquireAsync(user, default);
        Assert.NotNull(first);
        Assert.Null(await gate.TryAcquireAsync(user, default));

        await first!.DisposeAsync();
        var again = await gate.TryAcquireAsync(user, default);
        Assert.NotNull(again);
        await again!.DisposeAsync();
    }
}
