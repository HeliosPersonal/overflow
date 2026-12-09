using Overflow.DataSeederService.Services;

namespace Overflow.UnitTests;

public class LlmJsonTests
{
    [Fact]
    public void Clean_StripsMarkdownFencesAndSurroundingText()
    {
        var cleaned = LlmJson.Clean("```json\n{\"a\":1}\n```");

        Assert.Equal("{\"a\":1}", cleaned);
    }

    [Fact]
    public void Clean_ExtractsObjectFromChatter()
    {
        Assert.Equal("{\"a\":1}", LlmJson.Clean("Sure! {\"a\":1} hope it helps"));
    }

    [Fact]
    public void Clean_EscapesRawNewlinesInsideStringValues()
    {
        var cleaned = LlmJson.Clean("{\"explanation\":\"line1\nline2\"}");

        using var doc = System.Text.Json.JsonDocument.Parse(cleaned);
        Assert.Equal("line1\nline2", doc.RootElement.GetProperty("explanation").GetString());
    }

    [Fact]
    public void BuildAnswerPrompt_IncludesTagsOnlyWhenPresent()
    {
        var withTags = LlmPrompts.BuildAnswerPrompt("T", "body", ["c#", "ef"]);
        var without = LlmPrompts.BuildAnswerPrompt("T", "body", []);

        Assert.Contains("Tags: c#, ef", withTags.User);
        Assert.DoesNotContain("Tags:", without.User);
    }
}
