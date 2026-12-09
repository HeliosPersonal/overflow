using Marten;
using Overflow.StatsService.Extensions;
using Testcontainers.PostgreSql;

namespace Overflow.StatsService.Tests.Infrastructure;

public sealed class MartenFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;

    public string ConnectionString =>
        _container?.GetConnectionString() ?? throw new InvalidOperationException("Docker unavailable");

    public IDocumentStore Store { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await _container.StartAsync();

        Store = DocumentStore.For(opts =>
        {
            opts.Connection(ConnectionString);
            opts.ConfigureChatStats();
        });
    }

    public async Task DisposeAsync()
    {
        Store?.Dispose();
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class MartenCollection : ICollectionFixture<MartenFixture>
{
    public const string Name = "marten";
}
