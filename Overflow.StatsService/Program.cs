using JasperFx.Events;
using Marten;
using Overflow.Common.CommonExtensions;
using Overflow.ServiceDefaults;
using Overflow.StatsService.Extensions;
using Overflow.StatsService.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddEnvVariablesAndConfigureSecrets();
builder.ConfigureKeycloakFromSettings();
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.AddServiceDefaults();
builder.AddKeyCloakAuthentication();
builder.Services.AddCommandFlow(typeof(Program).Assembly);
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddHealthChecks()
    .AddRabbitMqHealthCheck();

await builder.UseWolverineWithRabbitMqAsync(opts => { opts.ApplicationAssembly = typeof(Program).Assembly; });

var connString = builder.Configuration.GetConnectionString("statDb")!;
await connString.EnsurePostgresDatabaseExistsAsync();
builder.Services.AddSingleton(new StatsWriteGate(connString));

builder.Services.AddMarten(opts =>
{
    opts.Connection(connString);
    opts.Events.StreamIdentity = StreamIdentity.AsString;

    opts.ConfigureChatStats();
}).UseLightweightSessions();

builder.Services.AddHostedService<ChatStatsSlotMigration>();

builder.AddFusionCacheWithRedis();

var app = builder.Build();

if (!app.Environment.IsProduction())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapDefaultEndpoints();

app.Run();
