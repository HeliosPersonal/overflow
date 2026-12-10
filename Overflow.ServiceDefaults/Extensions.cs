using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Overflow.ServiceDefaults;

public static class Extensions
{
    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        // Project OTLP environment variables from config to top-level for OpenTelemetry SDK
        builder.ProjectOtlpEnvironmentVariables();

        builder.ConfigureOpenTelemetry();

        builder.AddDefaultHealthChecks();

        builder.Services.AddServiceDiscovery();

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Recycle pooled connections before the peer (ingress/Kestrel keep-alive) silently closes them; stale
            // sockets otherwise surface as "Connection reset by peer" and a Polly retry on the first request.
            http.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            });
            http.AddStandardResilienceHandler();
            http.AddServiceDiscovery();
        });

        return builder;
    }
}
