namespace Overflow.ChatService.Features.Messages.Generation;

/// <summary>
/// Pairs a lazy event stream with the generation-lock lease taken for it. An <c>async</c> iterator body (and the
/// <c>await using</c> inside it) only runs once enumeration starts, so a stream that is returned but never started
/// (request aborted before the first <c>MoveNext</c>) would hold the lease until its TTL. Disposing this wrapper or
/// its enumerator releases the lease exactly once, whether or not the inner iterator ever ran.
/// </summary>
public sealed class LeasedStream : IAsyncEnumerable<ChatStreamEvent>, IAsyncDisposable
{
    private readonly IAsyncEnumerable<ChatStreamEvent> _inner;
    private readonly OnceDisposable _lease;

    public LeasedStream(IAsyncEnumerable<ChatStreamEvent> inner, IAsyncDisposable lease)
    {
        _inner = inner;
        _lease = lease as OnceDisposable ?? new OnceDisposable(lease);
    }

    /// <summary>Builds the stream from a factory that receives the idempotent lease to hand to the runner.</summary>
    public static LeasedStream Create(IAsyncDisposable lease, Func<IAsyncDisposable, IAsyncEnumerable<ChatStreamEvent>> factory)
    {
        var once = new OnceDisposable(lease);
        return new LeasedStream(factory(once), once);
    }

    public IAsyncEnumerator<ChatStreamEvent> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        new Enumerator(_inner.GetAsyncEnumerator(cancellationToken), _lease);

    public ValueTask DisposeAsync() => _lease.DisposeAsync();

    private sealed class Enumerator(IAsyncEnumerator<ChatStreamEvent> inner, OnceDisposable lease)
        : IAsyncEnumerator<ChatStreamEvent>
    {
        public ChatStreamEvent Current => inner.Current;

        public ValueTask<bool> MoveNextAsync() => inner.MoveNextAsync();

        public async ValueTask DisposeAsync()
        {
            try
            {
                await inner.DisposeAsync(); // runs the iterator's finally (persist partial) if it had started
            }
            finally
            {
                await lease.DisposeAsync();
            }
        }
    }

    private sealed class OnceDisposable(IAsyncDisposable inner) : IAsyncDisposable
    {
        private int _disposed;

        public ValueTask DisposeAsync() =>
            Interlocked.Exchange(ref _disposed, 1) == 1 ? ValueTask.CompletedTask : inner.DisposeAsync();
    }
}
