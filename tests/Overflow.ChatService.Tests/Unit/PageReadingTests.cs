using System.Net;
using System.Text;
using Overflow.ChatService.Llm.Search;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Unit;

public class PageReadingTests
{
    private readonly FakeSearchProvider _provider = new();
    private readonly FakeSearchQuota _quota = new();
    private readonly FakePageReader _reader = new();

    private SearchSession Session(SearchOptions? options = null) =>
        new(_provider, _quota, options ?? new SearchOptions { Url = "http://searxng:8080" }, "user-1", _reader);

    [Fact]
    public async Task TopResults_GetPageExcerpts_AndRestDoNot()
    {
        _provider.Results =
        [
            new("A", "https://a.example/", "sa"),
            new("B", "https://b.example/", "sb"),
            new("C", "https://c.example/", "sc"),
        ];
        _reader.Pages["https://a.example/"] = "Tomorrow +5C rain";
        _reader.Pages["https://b.example/"] = "Wind 10 km/h";
        _reader.Pages["https://c.example/"] = "never read";

        var text = await Session().SearchAsync("weather", default);

        Assert.Contains("Page excerpt:\nTomorrow +5C rain".ReplaceLineEndings(), text.ReplaceLineEndings());
        Assert.Contains("Wind 10 km/h", text);
        Assert.DoesNotContain("never read", text);
        Assert.Equal(["https://a.example/", "https://b.example/"], _reader.Requested);
    }

    [Fact]
    public async Task FailedPage_FallsBackToSnippet()
    {
        _provider.Results = [new("A", "https://a.example/", "only snippet")];

        var text = await Session().SearchAsync("q", default);

        Assert.Contains("only snippet", text);
        Assert.DoesNotContain("Page excerpt", text);
    }

    [Fact]
    public async Task SameUrl_IsReadOnlyOncePerSession()
    {
        _reader.Pages["https://one.example/a"] = "content";
        var session = Session();

        await session.SearchAsync("first", default);
        var second = await session.SearchAsync("second", default);

        Assert.Single(_reader.Requested);
        Assert.DoesNotContain("Page excerpt", second);
    }

    [Fact]
    public async Task PageReadCountZero_DisablesReading()
    {
        _reader.Pages["https://one.example/a"] = "content";

        var text = await Session(new SearchOptions { Url = "http://x", PageReadCount = 0 }).SearchAsync("q", default);

        Assert.Empty(_reader.Requested);
        Assert.DoesNotContain("Page excerpt", text);
    }

    [Fact]
    public async Task SlowPages_AreCutOffByTheBudget_AndSearchStillSucceeds()
    {
        _reader.OnRead = ct => Task.Delay(TimeSpan.FromSeconds(30), ct);

        var text = await Session(new SearchOptions { Url = "http://x", PageTimeoutSeconds = 1 }).SearchAsync("q", default);

        Assert.Contains("First snippet", text);
        Assert.DoesNotContain("Page excerpt", text);
    }

    [Fact]
    public async Task CallerCancellation_StillPropagates()
    {
        using var cts = new CancellationTokenSource();
        _reader.OnRead = ct =>
        {
            cts.Cancel();
            return Task.Delay(TimeSpan.FromSeconds(30), ct);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Session().SearchAsync("q", cts.Token));
    }

    [Fact]
    public void HtmlText_DropsChrome_AndPrefersMain()
    {
        var html = """
            <html><head><style>.a{}</style><script>var x=1;</script></head>
            <body><nav>Menu Home</nav><header>Site</header>
            <main><h1>Weather &amp; wind</h1><p>Tomorrow: <b>+5</b> &deg;C</p>
            <p>Rain 60%. Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat.</p></main>
            <footer>Copyright</footer></body></html>
            """;

        var text = HtmlText.Extract(html);

        Assert.Contains("Weather & wind", text);
        Assert.Contains("Tomorrow: +5 °C", text);
        Assert.DoesNotContain("Menu", text);
        Assert.DoesNotContain("var x", text);
        Assert.DoesNotContain("Copyright", text);
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("172.32.0.1", true)]
    [InlineData("2606:4700::1111", true)]
    public void IsPublic_BlocksInternalRanges(string ip, bool expected) =>
        Assert.Equal(expected, PublicOnlyConnect.IsPublic(IPAddress.Parse(ip)));

    private sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond());
    }

    private static HttpPageReader Reader(Func<HttpResponseMessage> respond) => new(new HttpClient(new StubHandler(respond)));

    [Fact]
    public async Task HttpPageReader_ExtractsHtmlText_AndTruncates()
    {
        var reader = Reader(() => new(HttpStatusCode.OK)
        {
            Content = new StringContent("<body><p>" + new string('x', 500) + "</p></body>", Encoding.UTF8, "text/html"),
        });

        var text = await reader.ReadAsync("https://a.example/", 100, default);

        Assert.NotNull(text);
        Assert.Equal(101, text!.Length); // 100 chars + ellipsis
        Assert.EndsWith("…", text);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "text/html")]
    [InlineData(HttpStatusCode.OK, "application/pdf")]
    [InlineData(HttpStatusCode.OK, "image/png")]
    public async Task HttpPageReader_ReturnsNull_ForErrorsAndNonText(HttpStatusCode code, string mediaType)
    {
        var reader = Reader(() => new(code) { Content = new StringContent("data", Encoding.UTF8, mediaType) });

        Assert.Null(await reader.ReadAsync("https://a.example/", 100, default));
    }

    [Fact]
    public async Task HttpPageReader_ReturnsNull_WhenRequestFails()
    {
        var reader = Reader(() => throw new HttpRequestException("boom"));

        Assert.Null(await reader.ReadAsync("https://a.example/", 100, default));
    }
}
