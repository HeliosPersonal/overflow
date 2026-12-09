using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Search;

public sealed class SearxngSearchProvider(HttpClient http, IOptions<SearchOptions> options) : ISearchProvider
{
    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken ct)
    {
        var opts = options.Value;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(opts.TimeoutSeconds));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);

        try
        {
            using var response = await http.GetAsync(
                $"search?q={Uri.EscapeDataString(query)}&format=json&safesearch=1", linked.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new SearchProviderException($"Search returned HTTP {(int)response.StatusCode}.");
            }

            var payload = await response.Content.ReadFromJsonAsync<SearxngResponse>(linked.Token);
            return (payload?.Results ?? [])
                .Select(i => Map(i, opts.SnippetChars))
                .OfType<SearchResult>()
                .Take(opts.MaxResults)
                .ToList();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new SearchProviderException("Search timed out.");
        }
        catch (HttpRequestException ex)
        {
            throw new SearchProviderException("Search is unavailable.", ex);
        }
        catch (JsonException ex)
        {
            throw new SearchProviderException("Search returned an invalid response.", ex);
        }
    }

    private static SearchResult? Map(SearxngItem item, int snippetChars)
    {
        // Only http(s) links ever reach the model or the UI (blocks javascript:, data:, file: …).
        if (!Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        var title = string.IsNullOrWhiteSpace(item.Title) ? uri.Host : item.Title.Trim();
        return new SearchResult(title, uri.AbsoluteUri, Truncate(item.Content?.Trim() ?? "", snippetChars));
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max].TrimEnd() + "…";

    private sealed record SearxngResponse([property: JsonPropertyName("results")] List<SearxngItem>? Results);

    private sealed record SearxngItem(
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("url")] string? Url,
        [property: JsonPropertyName("content")] string? Content);
}
