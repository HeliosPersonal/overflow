using System.Text.RegularExpressions;

namespace Overflow.DataSeederService.Services;

internal static class LlmJson
{
    internal static string Clean(string raw)
    {
        raw = raw.Trim();

        if (raw.StartsWith("```json"))
        {
            raw = raw["```json".Length..];
        }
        else if (raw.StartsWith("```"))
        {
            raw = raw["```".Length..];
        }

        if (raw.EndsWith("```"))
        {
            raw = raw[..^3];
        }

        raw = raw.Trim();

        var first = raw.IndexOf('{');
        var last = raw.LastIndexOf('}');
        if (first >= 0 && last > first)
        {
            raw = raw[first..(last + 1)];
        }

        raw = Regex.Replace(raw,
            @"(?<=:""\s*)([^""]*?)(?<!\\)\n([^""]*?"")",
            m => m.Value.Replace("\n", "\\n"),
            RegexOptions.Singleline);

        return raw;
    }
}
