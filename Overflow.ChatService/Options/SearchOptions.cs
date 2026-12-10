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
    /// <summary>How many of the top results per search have their page text fetched for the model (0 disables page reading).</summary>
    [Range(0, 5)] public int PageReadCount { get; set; } = 2;
    /// <summary>Maximum characters of extracted page text handed to the model per page.</summary>
    [Range(200, 20_000)] public int PageChars { get; set; } = 3000;
    /// <summary>Overall time budget for fetching the pages of one search.</summary>
    [Range(1, 30)] public int PageTimeoutSeconds { get; set; } = 6;
}
