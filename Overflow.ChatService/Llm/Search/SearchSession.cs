using System.ComponentModel;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Search;

public sealed record SearchCall(string? CallId, string Query, IReadOnlyList<SearchResult> Results, bool Failed);

public interface ISearchSessionFactory
{
    SearchSession Create(string userId);
}

public sealed class SearchSessionFactory(
    ISearchProvider provider,
    ISearchQuota quota,
    IOptions<SearchOptions> options) : ISearchSessionFactory
{
    public SearchSession Create(string userId) => new(provider, quota, options.Value, userId);
}

/// <summary>
/// One generation's web-search state: owns the <c>web_search</c> tool, records every call and numbers the
/// distinct sources globally (<c>[1]</c>, <c>[2]</c>, …) so model citations match the stored source list.
/// Calls are keyed by the provider call id so a FunctionResultContent maps to exactly its own call, even when
/// other tool calls (unknown tool, unbindable arguments) never reach <see cref="SearchAsync(string, string?, CancellationToken)"/>.
/// </summary>
public sealed class SearchSession
{
    private readonly ISearchProvider _provider;
    private readonly ISearchQuota _quota;
    private readonly SearchOptions _options;
    private readonly string _userId;
    private readonly object _gate = new();
    private readonly List<SearchCall> _calls = [];
    private readonly List<SearchResult> _sources = [];
    private int _attempts;

    public SearchSession(ISearchProvider provider, ISearchQuota quota, SearchOptions options, string userId)
    {
        _provider = provider;
        _quota = quota;
        _options = options;
        _userId = userId;
        Tool = AIFunctionFactory.Create(
            (Func<string, CancellationToken, Task<string>>)SearchAsync,
            "web_search",
            "Search the web. Use for recent events or facts you are unsure about. Returns numbered results with title, URL and a snippet.");
    }

    public AIFunction Tool { get; }
    public IReadOnlyList<SearchCall> Calls => _calls;

    /// <summary>Distinct sources in citation order (index + 1 = the number shown to the model).</summary>
    public IReadOnlyList<SearchResult> Sources => _sources;

    public bool TryGetCall(int index, out SearchCall call)
    {
        if (index >= 0 && index < _calls.Count)
        {
            call = _calls[index];
            return true;
        }

        call = null!;
        return false;
    }

    /// <summary>
    /// Finds the call recorded under <paramref name="callId"/>. When several calls share an id (duplicate provider ids,
    /// or none at all: null and empty are the same key), <paramref name="ordinal"/> picks the n-th of them in call order.
    /// </summary>
    public bool TryGetCallById(string? callId, int ordinal, out SearchCall call)
    {
        var key = callId ?? "";
        var found = _calls.Where(c => (c.CallId ?? "") == key).Skip(ordinal).FirstOrDefault();
        call = found!;
        return found is not null;
    }

    public Task<string> SearchAsync([Description("The search query")] string query, CancellationToken ct) =>
        SearchAsync(query, FunctionInvokingChatClient.CurrentContext?.CallContent.CallId, ct);

    public async Task<string> SearchAsync(string query, string? callId, CancellationToken ct)
    {
        query = (query ?? "").Trim();
        if (query.Length > _options.MaxQueryChars)
        {
            query = query[.._options.MaxQueryChars];
        }

        // Every attempt counts, including empty or over-limit ones; the cap is checked before quota or provider.
        if (Interlocked.Increment(ref _attempts) > _options.MaxCallsPerReply)
        {
            return Record(callId, query, [], failed: true,
                "Error: the search limit for this reply is reached. Answer with what you have and do not search again.");
        }

        if (query.Length == 0)
        {
            return Record(callId, query, [], failed: true, "Error: the search query is empty.");
        }

        if (!await _quota.TryAcquireAsync(_userId, ct))
        {
            return Record(callId, query, [], failed: true,
                "Error: the daily web search limit is reached. Answer without searching and tell the user.");
        }

        try
        {
            var results = await _provider.SearchAsync(query, ct);
            return results.Count == 0
                ? Record(callId, query, results, failed: false, "No results found.")
                : Record(callId, query, results, failed: false, Format(results));
        }
        catch (SearchProviderException)
        {
            return Record(callId, query, [], failed: true,
                "Error: web search is unavailable. Answer without searching and tell the user.");
        }
    }

    private string Format(IReadOnlyList<SearchResult> results)
    {
        var sb = new StringBuilder();
        foreach (var r in results)
        {
            var index = Register(r);
            sb.Append('[').Append(index).Append("] ").AppendLine(r.Title);
            sb.Append("URL: ").AppendLine(r.Url);
            sb.AppendLine(r.Snippet);
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }

    private int Register(SearchResult result)
    {
        lock (_gate)
        {
            var existing = _sources.FindIndex(s => s.Url == result.Url);
            if (existing >= 0)
            {
                return existing + 1;
            }

            _sources.Add(result);
            return _sources.Count;
        }
    }

    private string Record(string? callId, string query, IReadOnlyList<SearchResult> results, bool failed, string text)
    {
        lock (_gate)
        {
            _calls.Add(new SearchCall(callId, query, results, failed));
        }

        return text;
    }
}
