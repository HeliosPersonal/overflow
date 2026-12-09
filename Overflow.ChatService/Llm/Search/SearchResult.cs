namespace Overflow.ChatService.Llm.Search;

public sealed record SearchResult(string Title, string Url, string Snippet);

public interface ISearchProvider
{
    /// <summary>Returns up to the configured number of results. Throws <see cref="SearchProviderException"/> on provider failure or timeout.</summary>
    Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken ct);
}

public sealed class SearchProviderException(string message, Exception? inner = null) : Exception(message, inner);
