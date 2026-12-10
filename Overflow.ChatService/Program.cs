using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Llm.Search;
using Overflow.ChatService.Options;
using Overflow.Common.CommonExtensions;
using Overflow.ServiceDefaults;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

var builder = WebApplication.CreateBuilder(args);

builder.AddEnvVariablesAndConfigureSecrets();
builder.ConfigureKeycloakFromSettings();

var enumConverter = new JsonStringEnumConverter(JsonNamingPolicy.CamelCase);
builder.Services.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(enumConverter));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(enumConverter)); // SSE payloads
builder.Services.AddOpenApi();
builder.AddServiceDefaults();
builder.AddKeyCloakAuthentication();
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(ChatPolicies.FullAccount, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(ctx => !ctx.User.IsAnonymousGuest()));
builder.Services.AddCommandFlow(typeof(Program).Assembly);

builder.Services.AddChatOptions();
builder.Services.AddWebSearch();
builder.Services.AddModelCatalog();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<RedisKeys>();
builder.Services.AddSingleton<IModelRegistry, ModelRegistry>();
builder.Services.AddSingleton<IRateLimiter, RedisRateLimiter>();
builder.Services.AddSingleton<IGenerationLock, RedisGenerationLock>();
builder.Services.AddScoped<ITransactionalPublisher, WolverineTransactionalPublisher>();
builder.Services.AddScoped<GenerationRunner>();

var connString = builder.Configuration.GetConnectionString("chatDb");

builder.Services.AddHealthChecks()
    .AddDatabaseHealthCheck<ChatDbContext>()
    .AddRabbitMqHealthCheck();

builder.Services.AddDbContext<ChatDbContext>(o => o.UseNpgsql(connString),
    optionsLifetime: ServiceLifetime.Singleton);

var modelsDbUrl = builder.Configuration.GetConnectionString("modelsDb");
builder.Services.AddDbContext<ModelsDbContext>(o => o.UseNpgsql(modelsDbUrl));

// Registers IConnectionMultiplexer (used by the rate limiter and the generation lock).
builder.AddFusionCacheWithRedis();

await builder.UseWolverineWithRabbitMqAsync(opts =>
{
    opts.ApplicationAssembly = typeof(Program).Assembly;
    opts.PersistMessagesWithPostgresql(connString!);
    opts.UseEntityFrameworkCoreTransactions();
    opts.Policies.UseDurableOutboxOnAllSendingEndpoints();
});

var app = builder.Build();

if (!app.Environment.IsProduction())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapDefaultEndpoints();

await app.MigrateDbContextAsync<ChatDbContext>();
await app.MigrateDbContextAsync<ModelsDbContext>();
await app.SeedModelCatalogAsync();

app.Run();

public partial class Program;
