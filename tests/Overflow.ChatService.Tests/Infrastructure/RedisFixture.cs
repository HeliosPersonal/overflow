using StackExchange.Redis;
using Testcontainers.Redis;

namespace Overflow.ChatService.Tests.Infrastructure;

public sealed class RedisFixture : IAsyncLifetime
{
    private RedisContainer? _container;
    public IConnectionMultiplexer Redis { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        _container = new RedisBuilder("redis:7-alpine").Build();
        await _container.StartAsync();
        Redis = await ConnectionMultiplexer.ConnectAsync(_container.GetConnectionString());
    }

    public async Task DisposeAsync()
    {
        if (_container is null)
        {
            return;
        }

        Redis.Dispose();
        await _container.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class RedisCollection : ICollectionFixture<RedisFixture>
{
    public const string Name = "redis";
}
