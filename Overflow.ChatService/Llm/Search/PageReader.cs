using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Overflow.ChatService.Llm.Search;

public interface IPageReader
{
    /// <summary>Returns the readable text of the page, or null when it cannot be fetched or is not text. Never throws on fetch failure.</summary>
    Task<string?> ReadAsync(string url, int maxChars, CancellationToken ct);
}

public sealed partial class HttpPageReader(HttpClient http) : IPageReader
{
    private const int MaxBytes = 1_000_000;

    public async Task<string?> ReadAsync(string url, int maxChars, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is not ("text/html" or "application/xhtml+xml" or "text/plain"))
            {
                return null;
            }

            var bytes = await ReadLimitedAsync(await response.Content.ReadAsStreamAsync(ct), ct);
            var charset = response.Content.Headers.ContentType?.CharSet;
            var html = Decode(bytes, charset);
            var text = mediaType == "text/plain" ? Collapse(html) : HtmlText.Extract(html);
            return text.Length == 0 ? null : Truncate(text, maxChars);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task<byte[]> ReadLimitedAsync(Stream stream, CancellationToken ct)
    {
        await using var _ = stream;
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while (buffer.Length < MaxBytes && (read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static string Decode(byte[] bytes, string? charset)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(charset))
            {
                return Encoding.GetEncoding(charset.Trim('"')).GetString(bytes);
            }
        }
        catch (ArgumentException)
        {
            // unknown charset: fall back to UTF-8
        }

        return Encoding.UTF8.GetString(bytes);
    }

    internal static string Collapse(string text) => Whitespace().Replace(text, " ").Trim();

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max].TrimEnd() + "…";

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

/// <summary>Dependency-free HTML to plain-text extraction (drops scripts, styles and page chrome).</summary>
public static partial class HtmlText
{
    public static string Extract(string html)
    {
        html = Comments().Replace(html, " ");
        html = Dropped().Replace(html, " ");

        // Prefer the main content block when the page has one.
        var main = MainContent().Match(html);
        if (main.Success && main.Groups[2].Length > 200)
        {
            html = main.Groups[2].Value;
        }

        html = BlockBreaks().Replace(html, "\n");
        html = Tags().Replace(html, " ");
        var text = WebUtility.HtmlDecode(html);

        var lines = text.Split('\n')
            .Select(l => Whitespace().Replace(l, " ").Trim())
            .Where(l => l.Length > 0);
        return string.Join('\n', lines);
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"<(script|style|noscript|svg|nav|header|footer|aside|form|iframe|template)\b[^>]*>.*?</\1\s*>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Dropped();

    [GeneratedRegex(@"<(main|article)\b[^>]*>(.*?)</\1\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex MainContent();

    [GeneratedRegex(@"</?(p|div|br|li|ul|ol|tr|table|h[1-6]|section|blockquote|pre)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockBreaks();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"[ \t\r\f\v]+")]
    private static partial Regex Whitespace();
}
