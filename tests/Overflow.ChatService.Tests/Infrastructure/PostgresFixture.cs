using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Testcontainers.PostgreSql;

namespace Overflow.ChatService.Tests.Infrastructure;

public sealed class PostgresFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;

    public string ConnectionString =>
        _container?.GetConnectionString() ?? throw new InvalidOperationException("Docker unavailable");

    public ChatDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<ChatDbContext>().UseNpgsql(ConnectionString).Options);

    public ModelsDbContext CreateModelsDbContext() =>
        new(new DbContextOptionsBuilder<ModelsDbContext>().UseNpgsql(ConnectionString).Options);

    public async Task InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        _container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await _container.StartAsync();

        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();

        await using var modelsDb = CreateModelsDbContext();
        await modelsDb.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
