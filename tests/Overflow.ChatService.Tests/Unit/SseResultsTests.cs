using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Http;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Unit;

public class SseResultsTests
{
    private static async IAsyncEnumerable<ChatStreamEvent> Events()
    {
        yield return ChatStreamEvent.Delta("Hi");
        await Task.Yield();
        yield return ChatStreamEvent.Done(3, 1, false, 120, 40);
    }

    private static DefaultHttpContext NewContext(MemoryStream body, CancellationToken aborted = default)
    {
        var services = new ServiceCollection().AddLogging();
        services.ConfigureHttpJsonOptions(_ => { });
        var ctx = new DefaultHttpContext { RequestServices = services.BuildServiceProvider(), RequestAborted = aborted };
        ctx.Response.Body = body;
        return ctx;
    }

    [Fact]
    public async Task Stream_WritesNamedEvents_WithCamelCaseJson_AndNoBufferingHeaders()
    {
        var body = new MemoryStream();
        var ctx = NewContext(body);

        await SseResults.Stream(ctx.Response, Events()).ExecuteAsync(ctx);

        var text = Encoding.UTF8.GetString(body.ToArray());
        Assert.Contains("event: delta", text);
        Assert.Contains("data: {\"text\":\"Hi\"}", text);
        Assert.Contains("event: done", text);
        Assert.Contains("\"promptTokens\":3", text);
        Assert.StartsWith("text/event-stream", ctx.Response.ContentType);
        Assert.Contains("no-cache", ctx.Response.Headers.CacheControl.ToString());
        Assert.Equal("no", ctx.Response.Headers["X-Accel-Buffering"].ToString());
    }

    [Fact]
    public async Task Stream_ReleasesLease_WhenRequestAbortedBeforeIteratorStarts()
    {
        var gen = new FakeGenerationLock();
        var lease = (await gen.TryAcquireAsync("u", default))!;
        // The runner iterator never starts: body (and its `await using lease`) would never run.
        var events = new LeasedStream(Events(), lease);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var ctx = NewContext(new MemoryStream(), cts.Token);

        try
        {
            await SseResults.Stream(ctx.Response, events).ExecuteAsync(ctx);
        }
        catch (OperationCanceledException)
        {
            // expected for an aborted request
        }

        Assert.Equal(1, gen.Released);
    }

    [Fact]
    public async Task Stream_ReleasesLease_WhenResultFailsBeforeEnumerationBegins()
    {
        var gen = new FakeGenerationLock();
        var lease = (await gen.TryAcquireAsync("u", default))!;
        var events = new LeasedStream(Events(), lease);
        var ctx = new DefaultHttpContext(); // no RequestServices: the SSE result throws before touching the stream
        ctx.Response.Body = new MemoryStream();

        await Assert.ThrowsAnyAsync<Exception>(() => SseResults.Stream(ctx.Response, events).ExecuteAsync(ctx));

        Assert.Equal(1, gen.Released);
    }

    [Fact]
    public async Task LeasedStream_ReleasesLeaseOnce_WhenDisposedUnstarted_AndAgainDisposed()
    {
        var gen = new FakeGenerationLock();
        var lease = (await gen.TryAcquireAsync("u", default))!;
        var events = new LeasedStream(Events(), lease);

        await events.DisposeAsync();
        await events.DisposeAsync();

        Assert.Equal(1, gen.Released);
    }

    [Fact]
    public async Task LeasedStream_ReleasesLease_WhenEnumeratorDisposedBeforeFirstMoveNext()
    {
        var gen = new FakeGenerationLock();
        var lease = (await gen.TryAcquireAsync("u", default))!;
        var events = new LeasedStream(Events(), lease);

        await using (events.GetAsyncEnumerator()) { }

        Assert.Equal(1, gen.Released);
    }
}
