using System.ComponentModel.DataAnnotations;

namespace Overflow.ChatService.Options;

public sealed class SearchOptions
{
    public const string SectionName = "Search";

    /// <summary>Base URL of the SearXNG instance, e.g. http://searxng:8080.</summary>
    [Required, Url] public string Url { get; set; } = "";
    [Range(1, 60)] public int TimeoutSeconds { get; set; } = 8;
    [Range(1, 10_000)] public int DailyLimit { get; set; } = 50;
    [Range(1, 10)] public int MaxResults { get; set; } = 5;
    [Range(50, 2000)] public int SnippetChars { get; set; } = 300;
    [Range(8, 1000)] public int MaxQueryChars { get; set; } = 256;
    /// <summary>Attempted web_search calls allowed per reply, counted before quota or provider are touched.</summary>
    [Range(1, 10)] public int MaxCallsPerReply { get; set; } = 3;
}
