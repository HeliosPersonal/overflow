using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Overflow.ChatService.Data;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Common.CommonExtensions;
using Overflow.Contracts;
using RabbitMQ.Client;
using Wolverine;
using Wolverine.Tracking;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

namespace Overflow.ChatService.Tests.Integration;

/// <summary>
/// ChatService both publishes and locally handles ChatMessageCompleted (TopicTitleHandler). The event must still reach
/// other services' queues bound to the fanout exchange (StatsService), not just the local handler.
/// </summary>
[Collection(RabbitMqCollection.Name)]
public class ChatMessageCompletedRoutingTests(RabbitMqFixture rabbit, PostgresFixture pg)
{
    [DockerFact]
    public Task ChatMessageCompleted_HasLocalHandler_StillReachesOtherServicesQueue() =>
        AssertReachesStatsQueue(typeof(ChatMessageCompleted).FullName!,
            new ChatMessageCompleted(Guid.NewGuid(), Guid.NewGuid(), "u-1", "m", ChatMessageStatus.Completed,
                1, 2, false, 3, 4, false, false, DateTime.UtcNow), assertLocalHandlerRan: true);

    /// <summary>Control: no local handler in ChatService, so this already worked before the fix.</summary>
    [DockerFact]
    public Task ChatTopicCreated_NoLocalHandler_ReachesOtherServicesQueue() =>
        AssertReachesStatsQueue(typeof(ChatTopicCreated).FullName!,
            new ChatTopicCreated(Guid.NewGuid(), "u-1", "m", DateTime.UtcNow));

    /// <summary>Same trap for UserDeleted (ProfileService publishes and handles it; ChatService/StatsService must still get it).</summary>
    [DockerFact]
    public Task UserDeleted_HasLocalHandler_StillReachesOtherServicesQueue() =>
        AssertReachesStatsQueue(typeof(UserDeleted).FullName!, new UserDeleted("u-1"), viaOutbox: false);

    private async Task AssertReachesStatsQueue(string exchange, object evt, bool viaOutbox = true, bool assertLocalHandlerRan = false)
    {
        var statsQueue = $"{exchange}.Overflow.StatsService";
        var factory = new ConnectionFactory { Uri = new Uri(rabbit.ConnectionString) };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();

        // Simulates StatsService: its own durable queue bound to the shared fanout exchange.
        await channel.ExchangeDeclareAsync(exchange, ExchangeType.Fanout, durable: true);
        await channel.QueueDeclareAsync(statsQueue, durable: true, exclusive: false, autoDelete: false);
        await channel.QueueBindAsync(statsQueue, exchange, "");

        var builder = Host.CreateApplicationBuilder();
        builder.Environment.ApplicationName = "Overflow.ChatService";
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:messaging"] = rabbit.ConnectionString,
        });
        builder.Services.AddDbContext<ChatDbContext>(o => o.UseNpgsql(pg.ConnectionString),
            optionsLifetime: ServiceLifetime.Singleton);
        builder.Services.AddSingleton<IModelRegistry>(new FakeModelRegistry(new FakeChatClient()));
        builder.Services.AddScoped<ITransactionalPublisher, WolverineTransactionalPublisher>();

        await builder.UseWolverineWithRabbitMqAsync(opts =>
        {
            opts.ApplicationAssembly = typeof(Program).Assembly;
            opts.PersistMessagesWithPostgresql(pg.ConnectionString, "wolverine_routing_test");
            opts.UseEntityFrameworkCoreTransactions();
            opts.Policies.UseDurableOutboxOnAllSendingEndpoints();
        });

        using var host = builder.Build();
        await host.StartAsync();
        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
            var publisher = scope.ServiceProvider.GetRequiredService<ITransactionalPublisher>();

            async Task Publish()
            {
                if (viaOutbox)
                {
                    await publisher.SaveAndPublishAsync(db, [evt], CancellationToken.None);
                }
                else
                {
                    await scope.ServiceProvider.GetRequiredService<IMessageBus>().PublishAsync(evt);
                }
            }

            if (assertLocalHandlerRan)
            {
                // The local handler must keep working (now via ChatService's own Rabbit queue).
                var session = await host.TrackActivity().IncludeExternalTransports()
                    .Timeout(TimeSpan.FromSeconds(20))
                    .ExecuteAndWaitAsync((Func<IMessageContext, Task>)(_ => Publish()));
                Assert.NotEmpty(session.Executed.MessagesOf<ChatMessageCompleted>());
            }
            else
            {
                await Publish();
            }

            BasicGetResult? got = null;
            for (var i = 0; i < 50 && got is null; i++)
            {
                got = await channel.BasicGetAsync(statsQueue, autoAck: true);
                if (got is null) await Task.Delay(200);
            }

            Assert.NotNull(got);
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
