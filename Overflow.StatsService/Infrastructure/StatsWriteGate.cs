using Npgsql;

namespace Overflow.StatsService.Infrastructure;

/// <summary>
/// Serialises read-modify-write statistics intake across all pods using a Postgres session-level advisory lock held
/// on a dedicated connection. Inline projections load a document, mutate it and store it back; without this gate,
/// two concurrent handlers touching the same day/model document would lose one update.
/// Trade-off: intake is single-writer, which is fine for chat volume (a few events per second at most).
/// </summary>
public sealed class StatsWriteGate(string connectionString)
{
    private const long LockKey = 7_302_001;

    public async Task<IAsyncDisposable> AcquireAsync(CancellationToken ct)
    {
        var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("select pg_advisory_lock(@key)", connection);
            cmd.Parameters.AddWithValue("key", LockKey);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        return new Releaser(connection);
    }

    private sealed class Releaser(NpgsqlConnection connection) : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            try
            {
                await using var cmd = new NpgsqlCommand("select pg_advisory_unlock(@key)", connection);
                cmd.Parameters.AddWithValue("key", LockKey);
                await cmd.ExecuteNonQueryAsync(CancellationToken.None);
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }
}
