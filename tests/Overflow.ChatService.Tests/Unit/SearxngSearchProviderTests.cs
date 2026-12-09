using System.Net;
using System.Text;
using Overflow.ChatService.Llm.Search;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Tests.Unit;

public class SearxngSearchProviderTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            return respond(request, ct);
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static (SearxngSearchProvider Provider, StubHandler Handler) Create(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond, SearchOptions? options = null)
    {
        var handler = new StubHandler(respond);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://searxng:8080/") };
        var opts = options ?? new SearchOptions { Url = "http://searxng:8080" };
        return (new SearxngSearchProvider(http, Microsoft.Extensions.Options.Options.Create(opts)), handler);
    }

    [Fact]
    public async Task MapsResults_AndEncodesQuery()
    {
        var (provider, handler) = Create((_, _) => Task.FromResult(Json(
            """{"results":[{"title":"A","url":"https://a.example/x","content":"alpha"}]}""")));

        var results = await provider.SearchAsync("c# & .net", default);

        var r = Assert.Single(results);
        Assert.Equal(new SearchResult("A", "https://a.example/x", "alpha"), r);
        var url = handler.Last!.RequestUri!.AbsoluteUri;
        Assert.Contains("q=c%23%20%26%20.net", url);
        Assert.Contains("format=json", url);
    }

    [Fact]
    public async Task CapsAtMaxResults()
    {
        var (provider, _) = Create((_, _) => Task.FromResult(Json(
            """
            {"results":[
              {"title":"1","url":"https://a.example/1","content":"c"},
              {"title":"2","url":"https://a.example/2","content":"c"},
              {"title":"3","url":"https://a.example/3","content":"c"}]}
            """)), new SearchOptions { Url = "http://searxng:8080", MaxResults = 2 });

        var results = await provider.SearchAsync("q", default);

        Assert.Equal(["1", "2"], results.Select(r => r.Title));
    }

    [Fact]
    public async Task TruncatesSnippet()
    {
        var content = new string('x', 50);
        var (provider, _) = Create((_, _) => Task.FromResult(Json(
            $$"""{"results":[{"title":"T","url":"https://a.example/1","content":"{{content}}"}]}""")),
            new SearchOptions { Url = "http://searxng:8080", SnippetChars = 10 });

        var results = await provider.SearchAsync("q", default);

        Assert.Equal(new string('x', 10) + "…", Assert.Single(results).Snippet);
    }

    [Fact]
    public async Task DropsNonHttpUrls()
    {
        var (provider, _) = Create((_, _) => Task.FromResult(Json(
            """
            {"results":[
              {"title":"js","url":"javascript:alert(1)","content":"c"},
              {"title":"ftp","url":"ftp://a.example/f","content":"c"},
              {"title":"bad","url":"not a url","content":"c"},
              {"title":"ok","url":"https://a.example/ok","content":"c"}]}
            """)));

        var results = await provider.SearchAsync("q", default);

        Assert.Equal(["ok"], results.Select(r => r.Title));
    }

    [Fact]
    public async Task EmptyTitle_FallsBackToHost()
    {
        var (provider, _) = Create((_, _) => Task.FromResult(Json(
            """{"results":[{"title":"  ","url":"https://a.example/p","content":"c"}]}""")));

        var results = await provider.SearchAsync("q", default);

        Assert.Equal("a.example", Assert.Single(results).Title);
    }

    [Fact]
    public async Task MissingResultsArray_ReturnsEmpty()
    {
        var (provider, _) = Create((_, _) => Task.FromResult(Json("{}")));

        Assert.Empty(await provider.SearchAsync("q", default));
    }

    [Fact]
    public async Task NonSuccessStatus_Throws()
    {
        var (provider, _) = Create((_, _) => Task.FromResult(Json("{}", HttpStatusCode.Forbidden)));

        await Assert.ThrowsAsync<SearchProviderException>(() => provider.SearchAsync("q", default));
    }

    [Fact]
    public async Task Timeout_ThrowsProviderException()
    {
        var (provider, _) = Create(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Json("{}");
        }, new SearchOptions { Url = "http://searxng:8080", TimeoutSeconds = 1 });

        await Assert.ThrowsAsync<SearchProviderException>(() => provider.SearchAsync("q", default));
    }

    [Fact]
    public async Task CallerCancellation_PropagatesAsCancellation()
    {
        var (provider, _) = Create(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Json("{}");
        });
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.SearchAsync("q", cts.Token));
    }
}
