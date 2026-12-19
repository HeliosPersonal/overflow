using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Overflow.Common.Health;

/// <summary>
/// Health check that verifies RabbitMQ connectivity.
/// </summary>
public class RabbitMqHealthCheck(
    IConfiguration configuration,
    ILogger<RabbitMqHealthCheck> logger,
    string connectionStringName = "messaging") : IHealthCheck, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var connectionString = configuration.GetConnectionString(connectionStringName);

            if (string.IsNullOrEmpty(connectionString))
            {
                return HealthCheckResult.Unhealthy(
                    $"RabbitMQ connection string '{connectionStringName}' not configured");
            }

            var connectionUri = new Uri(connectionString);
            var vhost = connectionUri.AbsolutePath.TrimStart('/');
            if (string.IsNullOrEmpty(vhost)) vhost = "/";

            await _gate.WaitAsync(cancellationToken);
            try
            {
                if (_connection is null || !_connection.IsOpen)
                {
                    if (_connection is not null)
                        await _connection.DisposeAsync();
                    _connection = null;
                    var factory = new ConnectionFactory { Uri = connectionUri, AutomaticRecoveryEnabled = false };
                    _connection = await factory.CreateConnectionAsync(cancellationToken);
                }

                await using var channel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken);
            }
            finally
            {
                _gate.Release();
            }

            return HealthCheckResult.Healthy(
                $"Connected to {connectionUri.Host}:{connectionUri.Port} (vhost: {vhost})",
                new Dictionary<string, object>
                {
                    ["host"] = connectionUri.Host,
                    ["port"] = connectionUri.Port,
                    ["vhost"] = vhost,
                    ["status"] = "connected"
                });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "RabbitMQ health check failed: {Message}", ex.Message);
            return HealthCheckResult.Unhealthy($"Cannot connect to RabbitMQ: {ex.Message}", ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_connection is not null)
                await _connection.DisposeAsync();
        }
        finally
        {
            _gate.Release();
        }
    }
}
