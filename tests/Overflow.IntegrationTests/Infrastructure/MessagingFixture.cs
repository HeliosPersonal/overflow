using Marten;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using Overflow.ChatService.Data;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.Common.CommonExtensions;
using Overflow.Common.Options;
using Overflow.NotificationService.Channels;
using Overflow.NotificationService.Templates;
using Overflow.ProfileService.Data;
using Overflow.ProfileService.Services;
using Overflow.StatsService.Extensions;
using Overflow.StatsService.Infrastructure;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

namespace Overflow.IntegrationTests.Infrastructure;

/// <summary>
/// One RabbitMQ + one Postgres container and four real Wolverine hosts (Chat, Profile, Stats, Notification), each
/// wired like its service's Program.cs: same <c>UseWolverineWithRabbitMqAsync</c> from Overflow.Common, same
/// handler assembly, same ApplicationName (so same queue names), real databases. Only the outside world is faked
/// (LLM, Mailgun, Keycloak HTTP). The hosts share the broker exactly like the deployed services do.
///
/// KEEP IN SYNC with the Wolverine/DI section of each service's Program.cs.
/// </summary>
public sealed class MessagingFixture : IAsyncLifetime
{
    public const string ChatApp = "Overflow.ChatService";
    public const string ProfileApp = "Overflow.ProfileService";
    public const string StatsApp = "Overflow.StatsService";
    public const string NotificationApp = "Overflow.NotificationService";

    private RabbitMqContainer? _rabbit;
    private PostgreSqlContainer? _postgres;
    private readonly List<IHost> _hosts = [];

    public string RabbitConnectionString =>
        _rabbit?.GetConnectionString() ?? throw new InvalidOperationException("Docker unavailable");

    public IHost Chat { get; private set; } = null!;
    public IHost Profile { get; private set; } = null!;
    public IHost Stats { get; private set; } = null!;
    public IHost Notification { get; private set; } = null!;

    /// <summary>Hosts by application name.</summary>
    public IReadOnlyDictionary<string, IHost> Hosts => new Dictionary<string, IHost>
    {
        [ChatApp] = Chat, [ProfileApp] = Profile, [StatsApp] = Stats, [NotificationApp] = Notification,
    };

    public string ChatDb { get; private set; } = null!;
    public string ProfileDb { get; private set; } = null!;
    public string StatsDb { get; private set; } = null!;

    public FakeKeycloakHandler Keycloak { get; } = new();
    public RecordingEmailChannel Email { get; } = new();

    public IDocumentStore StatsStore => Stats.Services.GetRequiredService<IDocumentStore>();

    public async Task InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        _rabbit = new RabbitMqBuilder("rabbitmq:4-alpine").Build();
        _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await Task.WhenAll(_rabbit.StartAsync(), _postgres.StartAsync());

        ChatDb = await CreateDatabaseAsync("chatdb");
        ProfileDb = await CreateDatabaseAsync("profiledb");
        StatsDb = await CreateDatabaseAsync("statdb");

        await using (var chat = new ChatDbContext(new DbContextOptionsBuilder<ChatDbContext>().UseNpgsql(ChatDb).Options))
            await chat.Database.MigrateAsync();
        await using (var profile = new ProfileDbContext(new DbContextOptionsBuilder<ProfileDbContext>().UseNpgsql(ProfileDb).Options))
            await profile.Database.MigrateAsync();

        Chat = await Start(ChatApp, async b =>
        {
            b.Services.AddDbContext<ChatDbContext>(o => o.UseNpgsql(ChatDb), optionsLifetime: ServiceLifetime.Singleton);
            b.Services.AddSingleton<IModelRegistry>(new FakeModelRegistry());
            b.Services.AddScoped<ITransactionalPublisher, WolverineTransactionalPublisher>();
            await b.UseWolverineWithRabbitMqAsync(opts =>
            {
                opts.ApplicationAssembly = typeof(ChatDbContext).Assembly;
                opts.PersistMessagesWithPostgresql(ChatDb);
                opts.UseEntityFrameworkCoreTransactions();
                opts.Policies.UseDurableOutboxOnAllSendingEndpoints();
            });
        });

        Profile = await Start(ProfileApp, async b =>
        {
            b.Services.AddDbContext<ProfileDbContext>(o => o.UseNpgsql(ProfileDb));
            b.Services.AddSingleton<IOptions<KeycloakOptions>>(Options.Create(new KeycloakOptions
            {
                Url = "http://keycloak.test", ServiceName = "profile", Realm = "overflow", Audience = "overflow",
                ValidIssuers = ["http://keycloak.test/realms/overflow"],
                AdminClientId = "admin-cli", AdminClientSecret = "secret", NextJsClientId = null, NextJsClientSecret = null,
            }));
            b.Services.AddHttpClient<KeycloakAdminClient>().ConfigurePrimaryHttpMessageHandler(() => Keycloak);
            await b.UseWolverineWithRabbitMqAsync(opts =>
            {
                opts.ApplicationAssembly = typeof(ProfileDbContext).Assembly;
            });
        });

        Stats = await Start(StatsApp, async b =>
        {
            await b.UseWolverineWithRabbitMqAsync(opts =>
            {
                opts.ApplicationAssembly = typeof(StatsWriteGate).Assembly;
            });
            b.Services.AddSingleton(new StatsWriteGate(StatsDb));
            b.Services.AddMarten(opts =>
            {
                opts.Connection(StatsDb);
                opts.ConfigureChatStats();
            }).UseLightweightSessions();
        });

        Notification = await Start(NotificationApp, async b =>
        {
            b.Services.AddSingleton<ITemplateRenderer, TemplateRenderer>();
            b.Services.AddSingleton<INotificationChannel>(Email);
            await b.UseWolverineWithRabbitMqAsync(opts =>
            {
                opts.ApplicationAssembly = typeof(TemplateRenderer).Assembly;
            });
        });
    }

    private async Task<IHost> Start(string applicationName, Func<HostApplicationBuilder, Task> configure)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ApplicationName = applicationName });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:messaging"] = RabbitConnectionString,
        });
        await configure(builder);
        var host = builder.Build();
        await host.StartAsync();
        _hosts.Add(host);
        return host;
    }

    private async Task<string> CreateDatabaseAsync(string name)
    {
        var cs = new NpgsqlConnectionStringBuilder(_postgres!.GetConnectionString()) { Database = name }.ToString();
        await cs.EnsurePostgresDatabaseExistsAsync();
        return cs;
    }

    public ChatDbContext NewChatDb() =>
        new(new DbContextOptionsBuilder<ChatDbContext>().UseNpgsql(ChatDb).Options);

    public ProfileDbContext NewProfileDb() =>
        new(new DbContextOptionsBuilder<ProfileDbContext>().UseNpgsql(ProfileDb).Options);

    public async Task DisposeAsync()
    {
        foreach (var host in _hosts)
        {
            try { await host.StopAsync(); } catch { /* best effort */ }
            host.Dispose();
        }

        if (_rabbit is not null) await _rabbit.DisposeAsync();
        if (_postgres is not null) await _postgres.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class MessagingCollection : ICollectionFixture<MessagingFixture>
{
    public const string Name = "messaging";
}
