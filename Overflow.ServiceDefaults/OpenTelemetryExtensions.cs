using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Npgsql;
using Overflow.Common;

namespace Overflow.ServiceDefaults;

public static class OpenTelemetryExtensions
{
    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.ConfigureStandardConsoleLogging();

        // Add TraceId, SpanId, and ParentId to all log entries for distributed tracing
        builder.Logging.Configure(options =>
        {
            options.ActivityTrackingOptions = ActivityTrackingOptions.TraceId
                                              | ActivityTrackingOptions.SpanId
                                              | ActivityTrackingOptions.ParentId;
        });

        // Suppress noisy OTLP exporter HTTP client logs
        builder.Logging.AddFilter("System.Net.Http.HttpClient.OtlpTraceExporter.LogicalHandler", LogLevel.Warning);
        builder.Logging.AddFilter("System.Net.Http.HttpClient.OtlpTraceExporter.ClientHandler", LogLevel.Warning);
        builder.Logging.AddFilter("System.Net.Http.HttpClient.OtlpMetricExporter.LogicalHandler", LogLevel.Warning);
        builder.Logging.AddFilter("System.Net.Http.HttpClient.OtlpMetricExporter.ClientHandler", LogLevel.Warning);
        // Polly logs every successful attempt and pipeline execution at Information, one pair per outgoing
        // HTTP call. Retries and failures are logged at Warning and stay visible.
        builder.Logging.AddFilter("Polly", LogLevel.Warning);
        // Services authenticate with JWT bearer only and use no DataProtection-backed features,
        // so the "keys not persisted" warning is noise on every pod start.
        builder.Logging.AddFilter("Microsoft.AspNetCore.DataProtection", LogLevel.Error);

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource =>
            {
                var serviceVersion = typeof(OpenTelemetryExtensions).Assembly.GetName().Version?.ToString() ?? "1.0.0";
                var serviceName = builder.Configuration[ConfigurationKeys.OtelServiceName] ??
                                  builder.Environment.ApplicationName;

                resource.AddService(
                    serviceName: serviceName,
                    serviceNamespace: "overflow",
                    serviceVersion: serviceVersion);

                // Add standard resource attributes
                var attributes = new Dictionary<string, object>
                {
                    ["host.name"] = Environment.MachineName,
                    // Lowercase to match the OTel semantic convention and Aspire's
                    // auto-injected OTEL_RESOURCE_ATTRIBUTES value, preventing duplicate
                    // "production"/"Production" entries in the Aspire dashboard.
                    ["deployment.environment.name"] = builder.Environment.EnvironmentName.ToLowerInvariant()
                };

                resource.AddAttributes(attributes);

                // Applied last so OTEL_SERVICE_NAME and OTEL_RESOURCE_ATTRIBUTES override the defaults above.
                resource.AddEnvironmentVariableDetector();
            })
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddNpgsqlInstrumentation();
            })
            .WithTracing(tracing =>
            {
                tracing.AddSource(builder.Environment.ApplicationName)
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        options.RecordException = true;
                        options.EnrichWithHttpRequest = (activity, httpRequest) =>
                        {
                            activity.SetTag("http.client_ip", httpRequest.HttpContext.Connection.RemoteIpAddress);
                            activity.SetTag("http.request_content_length", httpRequest.ContentLength);
                        };
                        options.EnrichWithHttpResponse = (activity, httpResponse) =>
                        {
                            activity.SetTag("http.response_content_length", httpResponse.ContentLength);
                        };
                        // Exclude health check requests from tracing
                        options.Filter = context =>
                            !context.Request.Path.StartsWithSegments(HealthCheckExtensions.HealthEndpointPath)
                            && !context.Request.Path.StartsWithSegments(HealthCheckExtensions.AlivenessEndpointPath);
                    })
                    .AddHttpClientInstrumentation(options =>
                    {
                        options.RecordException = true;
                        options.EnrichWithHttpRequestMessage = (activity, httpRequestMessage) =>
                        {
                            activity.SetTag("http.request.method", httpRequestMessage.Method.Method);
                        };
                        options.EnrichWithHttpResponseMessage = (activity, httpResponseMessage) =>
                        {
                            activity.SetTag("http.response.status_code", (int)httpResponseMessage.StatusCode);
                        };
                    })
                    .AddEntityFrameworkCoreInstrumentation(options =>
                    {
                        options.EnrichWithIDbCommand = (activity, command) =>
                        {
                            activity.SetTag("db.statement", command.CommandText);
                            activity.SetTag("db.operation", command.CommandType.ToString());
                        };
                    });
            })
            .UseOtlpExporter(); // Reads OTEL_EXPORTER_OTLP_* from configuration; exports all three signals

        return builder;
    }

    /// <summary>
    /// Console logs: one JSON object per line (observability standard) unless running in Development
    /// or <c>OVERFLOW_LOG_FORMAT=text</c>, which keeps the readable text format for local work.
    /// </summary>
    private static void ConfigureStandardConsoleLogging(this IHostApplicationBuilder builder)
    {
        var format = builder.Configuration["OVERFLOW_LOG_FORMAT"];
        var useText = string.Equals(format, "text", StringComparison.OrdinalIgnoreCase)
                      || (string.IsNullOrEmpty(format) && builder.Environment.IsDevelopment());
        if (useText)
        {
            return;
        }

        var serviceName = builder.Configuration[ConfigurationKeys.OtelServiceName] ?? builder.Environment.ApplicationName;
        builder.Logging.AddConsoleFormatter<StandardJsonConsoleFormatter, StandardJsonConsoleFormatterOptions>(
            options => options.ServiceName = serviceName);
        builder.Logging.AddConsole(options => options.FormatterName = StandardJsonConsoleFormatter.FormatterName);
    }

    /// <summary>
    /// Projects environment variables from appsettings EnvironmentVariables:Values section to top-level configuration.
    /// This is required for OpenTelemetry's UseOtlpExporter() which reads OTEL_EXPORTER_OTLP_* from top-level config.
    ///
    /// Environment variables (staging/production):
    ///   OTEL_EXPORTER_OTLP_ENDPOINT — OTLP endpoint (in the cluster: the Grafana Alloy collector, http://grafana-alloy.monitoring.svc.cluster.local:4318)
    ///   OTEL_EXPORTER_OTLP_HEADERS  — optional auth header for the endpoint
    ///   OTEL_EXPORTER_OTLP_PROTOCOL — Transport protocol (e.g. http/protobuf)
    ///
    /// In development, OTEL_EXPORTER_OTLP_ENDPOINT and OTEL_EXPORTER_OTLP_PROTOCOL are provided via
    /// appsettings.Development.json (pointing to the local OTEL collector at http://localhost:4318).
    /// They must NOT appear in the base appsettings.json so they don't bleed into staging/production.
    ///
    /// Note: Values already present at top-level (e.g., from actual environment variables or Infisical secrets)
    /// take precedence and will NOT be overridden by appsettings values.
    /// </summary>
    internal static void ProjectOtlpEnvironmentVariables(this IHostApplicationBuilder builder)
    {
        // Source: appsettings EnvironmentVariables:Values:{KEY} = {VALUE}
        // Target: top-level config {KEY} = {VALUE} (e.g., OTEL_EXPORTER_OTLP_ENDPOINT)
        // Priority: Actual env vars / Infisical secrets > appsettings values

        var pairs = builder.Configuration
            .GetSection("EnvironmentVariables:Values")
            .GetChildren();

        var overlay = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in pairs)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value is null)
            {
                continue;
            }

            // Only add if not already present at top-level
            // This ensures environment variables and Infisical secrets take precedence over appsettings
            if (string.IsNullOrEmpty(builder.Configuration[kv.Key]))
            {
                overlay[kv.Key] = kv.Value;
            }
        }

        if (overlay.Count > 0)
        {
            builder.Configuration.AddInMemoryCollection(overlay);
        }
    }
}
