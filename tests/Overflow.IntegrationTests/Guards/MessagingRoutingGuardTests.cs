using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Overflow.Contracts;
using Overflow.IntegrationTests.Infrastructure;
using RabbitMQ.Client;
using Wolverine;

namespace Overflow.IntegrationTests.Guards;

/// <summary>
/// Guards the whole class of "published but never delivered" bugs (ChatMessageCompleted was routed only to ChatService's
/// in-process queue because ChatService also handled it, so StatsService never saw it).
///
/// For EVERY contract and EVERY service host (not just today's publisher/handler pairs) the message must be routed to
/// the shared Rabbit exchange and never to a Wolverine local queue; and every handling service must own the Rabbit
/// queue named {FullTypeName}.{ApplicationName} bound to that exchange.
/// </summary>
[Collection(MessagingCollection.Name)]
public class MessagingRoutingGuardTests(MessagingFixture fx)
{
    private static readonly Dictionary<string, Assembly> ServiceAssemblies = new()
    {
        [MessagingFixture.ChatApp] = typeof(Overflow.ChatService.Data.ChatDbContext).Assembly,
        [MessagingFixture.ProfileApp] = typeof(Overflow.ProfileService.Data.ProfileDbContext).Assembly,
        [MessagingFixture.StatsApp] = typeof(Overflow.StatsService.Infrastructure.StatsWriteGate).Assembly,
        [MessagingFixture.NotificationApp] = typeof(Overflow.NotificationService.Templates.TemplateRenderer).Assembly,
    };

    /// <summary>
    /// Contracts that deliberately have no publisher and/or no handler. Anything not listed here must have both.
    /// </summary>
    private static readonly Dictionary<Type, string> AllowedDead = new()
    {
        [typeof(AdminUserUpdated)] =
            "Kept on purpose, unused: no service publishes or handles it (phase-4 plan decision A13, "
            + "docs/superpowers/plans/2026-12-09-phase-4-qa-removal.md). Delete the record or give it both ends.",
    };

    public static IEnumerable<object[]> Contracts() => ContractCatalog.MessageContracts.Select(t => new object[] { t });

    [DockerTheory]
    [MemberData(nameof(Contracts))]
    public void Contract_published_from_any_service_goes_to_rabbit_never_to_a_local_queue(Type contract)
    {
        var message = RuntimeHelpers.GetUninitializedObject(contract);
        foreach (var (app, host) in fx.Hosts)
        {
            var bus = host.Services.GetRequiredService<IMessageBus>();
            var destinations = bus.PreviewSubscriptions(message).Select(e => e.Destination!).ToList();

            Assert.True(destinations.Count > 0, $"{contract.Name} published from {app} has no subscription at all");
            Assert.True(destinations.All(d => d.Scheme == "rabbitmq"),
                $"{contract.Name} published from {app} is routed to {string.Join(", ", destinations)}: it would never reach other "
                + "services' queues (conventional local routing must stay disabled, see WolverineExtensions)");
            Assert.Contains(destinations, d => d.ToString().Contains(contract.FullName!));
        }
    }

    [DockerFact]
    public async Task Every_handled_contract_has_its_own_rabbit_queue_per_handling_service()
    {
        var factory = new ConnectionFactory { Uri = new Uri(fx.RabbitConnectionString) };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();

        var checkedQueues = 0;
        foreach (var app in fx.Hosts.Keys)
        {
            foreach (var contract in ContractCatalog.HandledBy(fx, app).Where(ContractCatalog.MessageContracts.Contains))
            {
                var queue = $"{contract.FullName}.{app}";
                var declared = await channel.QueueDeclarePassiveAsync(queue); // throws if the queue does not exist
                Assert.Equal(queue, declared.QueueName);
                checkedQueues++;
            }
        }

        Assert.True(checkedQueues >= 8, $"expected the documented handler matrix, only found {checkedQueues} queues");
    }

    [DockerFact]
    public void Contract_handlers_and_publishers_match_the_documented_matrix()
    {
        // Keep in sync with tests/Overflow.IntegrationTests/README.md. A new publisher/handler must be added to both,
        // together with an end-to-end test in Events/.
        var expected = new Dictionary<Type, (string[] Publishers, string[] Handlers)>
        {
            [typeof(ChatTopicCreated)] = ([MessagingFixture.ChatApp], [MessagingFixture.StatsApp]),
            [typeof(ChatTopicDeleted)] = ([MessagingFixture.ChatApp], [MessagingFixture.StatsApp]),
            [typeof(ChatMessageCompleted)] = ([MessagingFixture.ChatApp], [MessagingFixture.ChatApp, MessagingFixture.StatsApp]),
            [typeof(ChatMessageRated)] = ([MessagingFixture.ChatApp], [MessagingFixture.StatsApp]),
            [typeof(UserDeleted)] = ([MessagingFixture.ProfileApp],
                [MessagingFixture.ChatApp, MessagingFixture.ProfileApp, MessagingFixture.StatsApp]),
            [typeof(SendNotification)] = ([MessagingFixture.NotificationApp], [MessagingFixture.NotificationApp]),
            [typeof(AdminUserUpdated)] = ([], []),
        };

        Assert.Equal(expected.Keys.Order(Comparer<Type>.Create((a, b) => string.CompareOrdinal(a.Name, b.Name))),
            ContractCatalog.MessageContracts);

        foreach (var contract in ContractCatalog.MessageContracts)
        {
            var handlers = fx.Hosts.Keys.Where(app => ContractCatalog.HandledBy(fx, app).Contains(contract)).Order().ToArray();
            var publishers = ContractCatalog.PublishersOf(contract, ServiceAssemblies).ToArray();
            Assert.Equal(expected[contract].Handlers.Order(), handlers);
            Assert.Equal(expected[contract].Publishers.Order(), publishers);
        }
    }

    [DockerFact]
    public void No_contract_is_dead_unless_allowlisted()
    {
        var problems = new List<string>();
        foreach (var contract in ContractCatalog.MessageContracts.Where(c => !AllowedDead.ContainsKey(c)))
        {
            if (!fx.Hosts.Keys.Any(app => ContractCatalog.HandledBy(fx, app).Contains(contract)))
                problems.Add($"{contract.Name} has no handler in any service");
            if (ContractCatalog.PublishersOf(contract, ServiceAssemblies).Count == 0)
                problems.Add($"{contract.Name} is never published by any service");
        }

        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [DockerFact]
    public void Allowlisted_dead_contracts_really_are_dead()
    {
        // An allowlist entry must not outlive the deadness it documents.
        foreach (var contract in AllowedDead.Keys)
        {
            Assert.DoesNotContain(fx.Hosts.Keys, app => ContractCatalog.HandledBy(fx, app).Contains(contract));
            Assert.Empty(ContractCatalog.PublishersOf(contract, ServiceAssemblies));
        }
    }

    /// <summary>
    /// CommandFlow handlers (named *Handler with a Handle method) look like Wolverine handlers too. Wolverine's
    /// conventional routing must not turn their commands/queries into Rabbit exchanges + queues.
    /// </summary>
    [DockerFact]
    public async Task Rabbit_queues_exist_only_for_contract_types()
    {
        var factory = new ConnectionFactory { Uri = new Uri(fx.RabbitConnectionString) };
        await using var connection = await factory.CreateConnectionAsync();

        var stray = new List<string>();
        foreach (var app in fx.Hosts.Keys)
        {
            foreach (var type in ContractCatalog.HandledBy(fx, app).Where(t => !ContractCatalog.MessageContracts.Contains(t)))
            {
                await using var channel = await connection.CreateChannelAsync(); // a failed passive declare closes the channel
                try
                {
                    await channel.QueueDeclarePassiveAsync($"{type.FullName}.{app}");
                    stray.Add($"{type.FullName}.{app}");
                }
                catch (RabbitMQ.Client.Exceptions.OperationInterruptedException)
                {
                    // 404: no such queue, as it should be
                }
            }
        }

        Assert.True(stray.Count == 0, "Rabbit queues exist for non-contract (CommandFlow) message types: " + string.Join(", ", stray));
    }
}
