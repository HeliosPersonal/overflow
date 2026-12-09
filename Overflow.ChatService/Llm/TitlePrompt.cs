using Microsoft.Extensions.AI;

namespace Overflow.ChatService.Llm;

public static class TitlePrompt
{
    public const int MaxWords = 8;
    public const int MaxLength = 60;
    private const int MaxInputChars = 1000;

    private static readonly char[] QuoteChars = ['"', '\'', '`', '*', '«', '»', '“', '”'];
    private static readonly char[] TrailingPunctuation = ['.', '!', '?', ':', ';', ','];

    public static IReadOnlyList<ChatMessage> Build(string userText, string assistantText) =>
    [
        new(ChatRole.System,
            "You write short chat titles. Reply with a title of at most 8 words, in the language of the " +
            "conversation, with no quotes and no trailing punctuation. Reply with the title only."),
        new(ChatRole.User,
            $"User: {Truncate(userText)}\nAssistant: {Truncate(assistantText)}\n\nTitle:"),
    ];

    public static string? Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var line = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? "";
        if (line.StartsWith("Title:", StringComparison.OrdinalIgnoreCase))
        {
            line = line["Title:".Length..];
        }

        line = line.Trim().Trim(QuoteChars).TrimEnd(TrailingPunctuation).Trim(QuoteChars).Trim();

        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return null;
        }

        var title = string.Join(' ', words.Take(MaxWords));
        return title.Length > MaxLength ? title[..MaxLength].TrimEnd() : title;
    }

    private static string Truncate(string text) =>
        text.Length <= MaxInputChars ? text : text[..MaxInputChars] + "…";
}
