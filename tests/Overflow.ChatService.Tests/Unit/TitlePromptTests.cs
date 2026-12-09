using Microsoft.Extensions.AI;
using Overflow.ChatService.Llm;

namespace Overflow.ChatService.Tests.Unit;

public class TitlePromptTests
{
    [Theory]
    [InlineData("\"Fixing EF migrations.\"", "Fixing EF migrations")]
    [InlineData("Title: Docker networking basics", "Docker networking basics")]
    [InlineData("**Kubernetes probes**", "Kubernetes probes")]
    [InlineData("Line one\nLine two", "Line one")]
    [InlineData("  spaced    out   title  ", "spaced out title")]
    public void Clean_NormalisesModelOutput(string raw, string expected)
    {
        Assert.Equal(expected, TitlePrompt.Clean(raw));
    }

    [Fact]
    public void Clean_CapsWordCount()
    {
        Assert.Equal("one two three four five six seven eight",
            TitlePrompt.Clean("one two three four five six seven eight nine ten"));
    }

    [Fact]
    public void Clean_CapsLength()
    {
        var title = TitlePrompt.Clean(new string('a', 200));
        Assert.Equal(TitlePrompt.MaxLength, title!.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    public void Clean_ReturnsNullForEmpty(string? raw)
    {
        Assert.Null(TitlePrompt.Clean(raw));
    }

    [Fact]
    public void Build_ProducesSystemAndUserMessages_WithTruncatedInputs()
    {
        var messages = TitlePrompt.Build(new string('q', 5000), "answer");

        Assert.Equal([ChatRole.System, ChatRole.User], messages.Select(m => m.Role));
        Assert.True(messages[1].Text.Length < 2500);
    }
}
