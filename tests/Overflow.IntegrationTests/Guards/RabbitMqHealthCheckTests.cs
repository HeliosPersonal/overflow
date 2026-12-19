using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Overflow.Common.CommonExtensions;
using Overflow.Common.Health;
using Overflow.IntegrationTests.Infrastructure;
using Testcontainers.RabbitMq;

namespace Overflow.IntegrationTests.Guards;

public class RabbitMqHealthCheckTests
{
    [DockerFact]
    public async Task ReusesConnectionAcrossConcurrentChecksAndReconnectsAfterBrokerRestart()
    {
        await using var broker = new RabbitMqBuilder("rabbitmq:4-alpine").Build();
        await broker.StartAsync();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:messaging"] = broker.GetConnectionString()
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddHealthChecks().AddRabbitMqHealthCheck();
        var provider = services.BuildServiceProvider();
        Assert.Same(provider.GetRequiredService<RabbitMqHealthCheck>(), provider.GetRequiredService<RabbitMqHealthCheck>());
        var checks = provider.GetRequiredService<HealthCheckService>();

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => checks.CheckHealthAsync()));
        Assert.All(results, result => Assert.Equal(HealthStatus.Healthy, result.Status));
        var first = await broker.ExecAsync(["rabbitmqctl", "-q", "list_connections", "name"]);
        Assert.Equal(0, first.ExitCode);
        var connection = Assert.Single(first.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(line => line != "name").ToArray());

        Assert.Equal(HealthStatus.Healthy, (await checks.CheckHealthAsync()).Status);
        var second = await broker.ExecAsync(["rabbitmqctl", "-q", "list_connections", "name"]);
        Assert.Equal(connection, Assert.Single(second.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(line => line != "name").ToArray()));

        var stop = await broker.ExecAsync(["rabbitmqctl", "stop_app"]);
        Assert.Equal(0, stop.ExitCode);
        var start = await broker.ExecAsync(["rabbitmqctl", "start_app"]);
        Assert.Equal(0, start.ExitCode);
        Assert.Equal(HealthStatus.Healthy, (await checks.CheckHealthAsync()).Status);
        var third = await broker.ExecAsync(["rabbitmqctl", "-q", "list_connections", "name"]);
        Assert.NotEqual(connection, Assert.Single(third.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(line => line != "name").ToArray()));

        await provider.DisposeAsync();
        var last = await broker.ExecAsync(["rabbitmqctl", "-q", "list_connections", "name"]);
        Assert.Empty(last.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(line => line != "name").ToArray());
    }
}
