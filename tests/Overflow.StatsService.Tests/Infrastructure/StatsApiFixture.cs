using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Marten;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using RabbitMQ.Client;
using Overflow.Common;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Testcontainers.Redis;
using Wolverine;
using Wolverine.RabbitMQ;
using ZiggyCreatures.Caching.Fusion;

namespace Overflow.StatsService.Tests.Infrastructure;

/// <summary>
/// Boots the REAL StatsService (<c>Program</c>: Marten + inline projection, StatsWriteGate, Wolverine over RabbitMQ,
/// FusionCache over Redis, controllers) against Testcontainers Postgres/RabbitMQ/Redis. Only authentication is swapped
/// for a header-driven test scheme (Keycloak is not available) and the clock is pinned. Events are published through a
/// separate Wolverine host configured like ChatService (conventional routing, no local routing).
/// </summary>
public sealed class StatsApiFixture : IAsyncLifetime
{
    /// <summary>The pinned "now" of the service under test.</summary>
    public static readonly DateTimeOffset Now = new(2031, 1, 5, 12, 0, 0, TimeSpan.Zero);

    private PostgreSqlContainer? _pg;
    private RabbitMqContainer? _rabbit;
    private RedisContainer? _redis;
    private WebApplicationFactory<Program>? _factory;
    private IHost? _publisher;
    private string _rabbitUri = "";
    private readonly Dictionary<string, string?> _previousEnv = new();

    public string PostgresConnectionString { get; private set; } = "";
    public IDocumentStore Store => _factory!.Services.GetRequiredService<IDocumentStore>();
    public IFusionCache Cache => _factory!.Services.GetRequiredService<IFusionCache>();

    public async Task InitializeAsync()
    {
        if (!DockerAvailability.IsAvailable)
        {
            return;
        }

        _pg = new PostgreSqlBuilder("postgres:17-alpine").Build();
        _rabbit = new RabbitMqBuilder("rabbitmq:4-management-alpine").WithPortBinding(15672, true).Build();
        _redis = new RedisBuilder("redis:7-alpine").Build();
        await Task.WhenAll(_pg.StartAsync(), _rabbit.StartAsync(), _redis.StartAsync());

        _rabbitUri = _rabbit.GetConnectionString();
        var pg = new NpgsqlConnectionStringBuilder(_pg.GetConnectionString()) { Database = "statdb_e2e" };
        PostgresConnectionString = pg.ToString();

        // Program reads these while building, before any WebApplicationFactory hook can run, so use env vars.
        SetEnv("ConnectionStrings__statDb", PostgresConnectionString);
        SetEnv("ConnectionStrings__messaging", _rabbitUri);
        SetEnv("ConnectionStrings__stat-redis", _redis.GetConnectionString());

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Warning));
            b.ConfigureServices(s =>
            {
                s.RemoveAll<TimeProvider>();
                s.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
                s.AddAuthentication().AddScheme<AuthenticationSchemeOptions, HeaderAuthHandler>(HeaderAuthHandler.Scheme, _ => { });
                s.PostConfigure<AuthenticationOptions>(o =>
                {
                    o.DefaultScheme = HeaderAuthHandler.Scheme;
                    o.DefaultAuthenticateScheme = HeaderAuthHandler.Scheme;
                    o.DefaultChallengeScheme = HeaderAuthHandler.Scheme;
                    o.DefaultForbidScheme = HeaderAuthHandler.Scheme;
                });
            });
        });
        _ = _factory.Server; // forces the host (and Wolverine listeners / Marten schema) to start

        _publisher = await Host.CreateDefaultBuilder().UseWolverine(opts =>
        {
            opts.UseRabbitMq(new Uri(_rabbitUri)).AutoProvision().UseConventionalRouting();
            opts.Policies.DisableConventionalLocalRouting();
        }).StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_publisher is not null)
        {
            await _publisher.StopAsync();
            _publisher.Dispose();
        }

        _factory?.Dispose();
        foreach (var (k, v) in _previousEnv)
        {
            Environment.SetEnvironmentVariable(k, v);
        }

        await Task.WhenAll(
            _pg?.DisposeAsync().AsTask() ?? Task.CompletedTask,
            _rabbit?.DisposeAsync().AsTask() ?? Task.CompletedTask,
            _redis?.DisposeAsync().AsTask() ?? Task.CompletedTask);
    }

    private void SetEnv(string key, string value)
    {
        _previousEnv[key] = Environment.GetEnvironmentVariable(key);
        Environment.SetEnvironmentVariable(key, value);
    }

    // ─── state control ──────────────────────────────────────────────────

    /// <summary>Wipes every stored statistic (documents + events) and the public-endpoint cache.</summary>
    public async Task ResetAsync()
    {
        await Store.Advanced.Clean.DeleteAllDocumentsAsync();
        await Store.Advanced.Clean.DeleteAllEventDataAsync();
        await ClearCacheAsync();
    }

    public async Task ClearCacheAsync() => await Cache.RemoveByTagAsync(CacheTags.ChatPublic);

    // ─── publishing / waiting ───────────────────────────────────────────

    public async Task PublishAsync(params object[] messages)
    {
        var bus = _publisher!.Services.GetRequiredService<IMessageBus>();
        foreach (var m in messages)
        {
            await bus.PublishAsync(m);
        }
    }

    /// <summary>
    /// Simulates RabbitMQ at-least-once redelivery: publishes the message once through Wolverine, captures the exact
    /// wire message (body + properties incl. the Wolverine message_id) via a temporary tap queue, then republishes
    /// that identical message <paramref name="extraCopies"/> more times to the same exchange.
    /// </summary>
    public async Task PublishWithRedeliveriesAsync(object message, int extraCopies)
    {
        var exchange = message.GetType().FullName!;
        var factory = new ConnectionFactory { Uri = new Uri(_rabbitUri) };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        var tap = (await channel.QueueDeclareAsync(queue: "", durable: false, exclusive: true, autoDelete: true)).QueueName;
        await channel.QueueBindAsync(tap, exchange, "");

        await PublishAsync(message);

        BasicGetResult? captured = null;
        await WaitUntilAsync(async () =>
        {
            captured = await channel.BasicGetAsync(tap, autoAck: true);
            return captured is not null;
        }, $"tap copy of {exchange}", 30);

        var src = captured!.BasicProperties;
        var props = new BasicProperties
        {
            MessageId = src.MessageId, CorrelationId = src.CorrelationId, ContentType = src.ContentType,
            ContentEncoding = src.ContentEncoding, Type = src.Type, DeliveryMode = src.DeliveryMode,
            Timestamp = src.Timestamp, Headers = src.Headers is null ? null : new Dictionary<string, object?>(src.Headers),
        };
        Assert.False(string.IsNullOrEmpty(props.MessageId)); // Wolverine's envelope id travels as message_id
        for (var i = 0; i < extraCopies; i++)
        {
            await channel.BasicPublishAsync(exchange, "", mandatory: false, basicProperties: props, body: captured.Body);
        }
    }

    /// <summary>Waits until every Overflow.Contracts queue is empty (ready) and then a grace period for in-flight handlers.</summary>
    public async Task WaitForConsumersIdleAsync(int graceMs = 2000)
    {
        var factory = new ConnectionFactory { Uri = new Uri(_rabbitUri) };
        await using var connection = await factory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        var queues = (await QueueNamesAsync()).Where(q => q.StartsWith("Overflow.Contracts.", StringComparison.Ordinal)).ToArray();
        await WaitUntilAsync(async () =>
        {
            foreach (var q in queues)
            {
                if ((await channel.QueueDeclarePassiveAsync(q)).MessageCount > 0)
                {
                    return false;
                }
            }

            return true;
        }, "RabbitMQ queues drained", 60);
        await Task.Delay(graceMs);
    }

    public async Task<long> ProcessedMessageCountAsync()
    {
        await using var conn = new NpgsqlConnection(PostgresConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("select count(*) from mt_doc_processedmessage", conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    /// <summary>Publishes all messages concurrently (to exercise the advisory-lock gate under parallel handlers).</summary>
    public async Task PublishConcurrentlyAsync(IEnumerable<object> messages)
    {
        var bus = _publisher!.Services.GetRequiredService<IMessageBus>();
        await Task.WhenAll(messages.Select(m => bus.PublishAsync(m).AsTask()));
    }

    public async Task<long> EventCountAsync()
    {
        await using var conn = new NpgsqlConnection(PostgresConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("select count(*) from mt_events where type <> 'tombstone'", conn);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<Dictionary<string, long>> EventTypeCountsAsync()
    {
        await using var conn = new NpgsqlConnection(PostgresConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("select type, count(*) from mt_events where type <> 'tombstone' group by type", conn);
        await using var r = await cmd.ExecuteReaderAsync();
        var result = new Dictionary<string, long>();
        while (await r.ReadAsync())
        {
            result[r.GetString(0)] = r.GetInt64(1);
        }

        return result;
    }

    public async Task WaitForEventsAsync(long expected, int timeoutSeconds = 60) =>
        await WaitUntilAsync(async () => await EventCountAsync() >= expected, $"{expected} events in mt_events", timeoutSeconds);

    public static async Task WaitUntilAsync(Func<Task<bool>> condition, string description, int timeoutSeconds = 60)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException($"Timed out after {timeoutSeconds}s waiting for: {description}");
    }

    /// <summary>Messages sitting in any dead-letter queue, via the RabbitMQ management API (0 when none exists).</summary>
    public async Task<long> DeadLetterCountAsync()
    {
        using var http = new HttpClient { BaseAddress = new Uri($"http://{_rabbit!.Hostname}:{_rabbit.GetMappedPublicPort(15672)}/") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(new Uri(_rabbitUri).UserInfo))));
        var queues = JsonNode.Parse(await http.GetStringAsync("api/queues"))!.AsArray();
        return queues
            .Where(q => q!["name"]!.GetValue<string>().Contains("dead", StringComparison.OrdinalIgnoreCase))
            .Sum(q => q!["messages"]?.GetValue<long>() ?? 0);
    }

    public async Task<string[]> QueueNamesAsync()
    {
        using var http = new HttpClient { BaseAddress = new Uri($"http://{_rabbit!.Hostname}:{_rabbit.GetMappedPublicPort(15672)}/") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(new Uri(_rabbitUri).UserInfo))));
        return JsonNode.Parse(await http.GetStringAsync("api/queues"))!.AsArray().Select(q => q!["name"]!.GetValue<string>()).ToArray();
    }

    // ─── HTTP ───────────────────────────────────────────────────────────

    public HttpClient Anonymous() => _factory!.CreateClient();

    public HttpClient As(string userId, params string[] roles)
    {
        var c = _factory!.CreateClient();
        c.DefaultRequestHeaders.Add(HeaderAuthHandler.UserHeader, userId);
        if (roles.Length > 0)
        {
            c.DefaultRequestHeaders.Add(HeaderAuthHandler.RolesHeader, string.Join(',', roles));
        }

        return c;
    }

    public HttpClient Admin() => As("admin-1", "admin");

    /// <summary>GET and return the raw response body (exactly what the API serialised), asserting 200.</summary>
    public static async Task<string> GetRawAsync(HttpClient client, string url)
    {
        var res = await client.GetAsync(url);
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.IsSuccessStatusCode, $"{url} -> {(int)res.StatusCode}: {body}");
        return body;
    }

    public static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    public static void WriteWebappFixture(string name, string rawJson)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Overflow.slnx")))
        {
            dir = dir.Parent;
        }

        if (dir is null)
        {
            return;
        }

        var target = Path.Combine(dir.FullName, "webapp", "src", "lib", "schemas", "__fixtures__");
        Directory.CreateDirectory(target);
        var pretty = JsonNode.Parse(rawJson)!.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(target, name), pretty + "\n");
    }
}

/// <summary>Test authentication: <c>X-Test-User</c> = user id (absent → anonymous), <c>X-Test-Roles</c> = comma-separated roles.</summary>
public sealed class HeaderAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Scheme = "TestHeader";
    public const string UserHeader = "X-Test-User";
    public const string RolesHeader = "X-Test-Roles";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(UserHeader, out var user) || string.IsNullOrEmpty(user))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.ToString()) };
        if (Request.Headers.TryGetValue(RolesHeader, out var roles))
        {
            claims.AddRange(roles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries).Select(r => new Claim(ClaimTypes.Role, r)));
        }

        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme)), Scheme);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

[CollectionDefinition(Name)]
public sealed class StatsApiCollection : ICollectionFixture<StatsApiFixture>
{
    public const string Name = "stats-api";
}
