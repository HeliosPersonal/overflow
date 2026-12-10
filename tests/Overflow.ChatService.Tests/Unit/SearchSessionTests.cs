using Overflow.ChatService.Llm.Search;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Unit;

public class SearchSessionTests
{
    private readonly FakeSearchProvider _provider = new();
    private readonly FakeSearchQuota _quota = new();

    private SearchSession Session(SearchOptions? options = null) =>
        new(_provider, _quota, options ?? new SearchOptions { Url = "http://searxng:8080" }, "user-1");

    [Fact]
    public void Tool_IsNamedWebSearch()
    {
        Assert.Equal("web_search", Session().Tool.Name);
    }

    [Fact]
    public async Task Search_ReturnsNumberedList_AndRecordsTheCall()
    {
        var session = Session();

        var text = await session.SearchAsync("dotnet", default);

        Assert.Contains("[1] Title 1", text);
        Assert.Contains("https://one.example/a", text);
        Assert.Contains("First snippet", text);
        var call = Assert.Single(session.Calls);
        Assert.Equal("dotnet", call.Query);
        Assert.False(call.Failed);
        Assert.Equal(["https://one.example/a"], session.Sources.Select(s => s.Url));
    }

    [Fact]
    public async Task Numbering_IsGlobalAcrossCalls_AndDeduplicatedByUrl()
    {
        var session = Session();
        await session.SearchAsync("first", default);
        _provider.Results =
        [
            new("Title 1 again", "https://one.example/a", "dup"),
            new("Title 2", "https://two.example/b", "second"),
        ];

        var text = await session.SearchAsync("second", default);

        Assert.Contains("[1] Title 1 again", text);
        Assert.Contains("[2] Title 2", text);
        Assert.Equal(["https://one.example/a", "https://two.example/b"], session.Sources.Select(s => s.Url));
    }

    [Fact]
    public async Task EmptyQuery_IsFailed_AndSkipsProviderAndQuota()
    {
        var session = Session();

        var text = await session.SearchAsync("   ", default);

        Assert.Contains("empty", text);
        Assert.True(Assert.Single(session.Calls).Failed);
        Assert.Empty(_provider.Queries);
        Assert.Equal(0, _quota.Calls);
    }

    [Fact]
    public async Task LongQuery_IsTruncated()
    {
        var session = Session(new SearchOptions { Url = "http://searxng:8080", MaxQueryChars = 20 });

        await session.SearchAsync(new string('a', 100), default);

        Assert.Equal(20, Assert.Single(_provider.Queries).Length);
    }

    [Fact]
    public async Task QuotaExhausted_IsFailed_AndSkipsProvider()
    {
        _quota.Allowed = false;
        var session = Session();

        var text = await session.SearchAsync("dotnet", default);

        Assert.Contains("limit", text);
        Assert.True(Assert.Single(session.Calls).Failed);
        Assert.Empty(_provider.Queries);
    }

    [Fact]
    public async Task ProviderFailure_IsReturnedAsText_NotThrown()
    {
        _provider.Throw = true;
        var session = Session();

        var text = await session.SearchAsync("dotnet", default);

        Assert.Contains("unavailable", text);
        Assert.True(Assert.Single(session.Calls).Failed);
    }

    [Fact]
    public async Task NoResults_IsNotAFailure()
    {
        _provider.Results = [];
        var session = Session();

        var text = await session.SearchAsync("dotnet", default);

        Assert.Contains("No results", text);
        Assert.False(Assert.Single(session.Calls).Failed);
    }

    [Fact]
    public async Task TryGetCall_ReturnsCallsInOrder()
    {
        var session = Session();
        await session.SearchAsync("one", default);
        await session.SearchAsync("two", default);

        Assert.True(session.TryGetCall(1, out var second));
        Assert.Equal("two", second.Query);
        Assert.False(session.TryGetCall(2, out _));
    }

    [Fact]
    public async Task CallsBeyondTheReplyLimit_AreFailed_AndSkipProviderAndQuota()
    {
        var session = Session();
        for (var i = 1; i <= 3; i++)
        {
            await session.SearchAsync($"query {i}", default);
        }

        var text = await session.SearchAsync("query 4", default);

        Assert.Contains("limit", text);
        Assert.Equal(4, session.Calls.Count);
        Assert.True(session.Calls[3].Failed);
        Assert.Equal(3, _provider.Queries.Count);
        Assert.Equal(3, _quota.Calls);
    }

    [Fact]
    public async Task ParallelCalls_AreCappedAtTheReplyLimit()
    {
        _provider.OnSearch = ct => Task.Delay(20, ct);
        var session = Session();

        await Task.WhenAll(Enumerable.Range(1, 6).Select(i => session.SearchAsync($"query {i}", default)));

        Assert.Equal(6, session.Calls.Count);
        Assert.Equal(3, session.Calls.Count(c => c.Failed));
        Assert.Equal(3, _provider.Queries.Count);
        Assert.Equal(3, _quota.Calls);
    }
}
