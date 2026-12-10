using Microsoft.Extensions.Hosting.Internal;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

[Collection(RedisCollection.Name)]
public class RedisSearchQuotaTests(RedisFixture redis)
{
    private static readonly HostingEnvironment Env = new() { EnvironmentName = "Test" };

    private RedisSearchQuota Quota(int dailyLimit) => new(
        redis.Redis,
        Microsoft.Extensions.Options.Options.Create(new SearchOptions { Url = "http://searxng:8080", DailyLimit = dailyLimit }),
        new RedisKeys(Env));

    [DockerFact]
    public async Task AllowsUpToDailyLimit_ThenDenies_AndDoesNotOvercount()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var quota = Quota(2);

        Assert.True(await quota.TryAcquireAsync(user, default));
        Assert.True(await quota.TryAcquireAsync(user, default));
        Assert.False(await quota.TryAcquireAsync(user, default));
        Assert.False(await quota.TryAcquireAsync(user, default));
    }

    [DockerFact]
    public async Task IsPerUser()
    {
        var quota = Quota(1);

        Assert.True(await quota.TryAcquireAsync($"a-{Guid.NewGuid():N}", default));
        Assert.True(await quota.TryAcquireAsync($"b-{Guid.NewGuid():N}", default));
    }
}
