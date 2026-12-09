using System.Net.ServerSentEvents;
using Overflow.ChatService.Features.Messages.Generation;

namespace Overflow.ChatService.Http;

public static class SseResults
{
    public static IResult Stream(HttpResponse response, IAsyncEnumerable<ChatStreamEvent> events)
    {
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no"; // tell NGINX not to buffer
        var sse = TypedResults.ServerSentEvents(events.Select(e => new SseItem<object>(e.Data, e.Event)));
        return events is IAsyncDisposable disposable ? new DisposingResult(sse, disposable) : sse;
    }

    /// <summary>Guarantees the stream's resources (generation lease) are released even if it was never enumerated.</summary>
    private sealed class DisposingResult(IResult inner, IAsyncDisposable resource) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            try
            {
                await inner.ExecuteAsync(httpContext);
            }
            finally
            {
                await resource.DisposeAsync();
            }
        }
    }
}
