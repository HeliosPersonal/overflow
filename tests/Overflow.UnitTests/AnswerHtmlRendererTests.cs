using Overflow.DataSeederService.Models;
using Overflow.DataSeederService.Services;

namespace Overflow.UnitTests;

public class AnswerHtmlRendererTests
{
    [Fact]
    public void RenderIfValid_RendersExplanationPointsAndEncodedCode()
    {
        var dto = new AnswerGenerationDto
        {
            Explanation = "Use a dictionary lookup for constant time access.",
            Points = ["Prefer TryGetValue", "  "],
            CodeSnippet = "if (a < b) {}",
            Language = "C#"
        };

        var html = AnswerHtmlRenderer.RenderIfValid(dto);

        Assert.NotNull(html);
        Assert.Contains("<li>Prefer TryGetValue</li>", html);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<li>"));
        Assert.Contains("class=\"language-csharp\"", html);
        Assert.Contains("a &lt; b", html);
    }

    [Fact]
    public void RenderIfValid_RejectsEmptyExplanation()
    {
        Assert.Null(AnswerHtmlRenderer.RenderIfValid(new AnswerGenerationDto { Explanation = " " }));
    }
}
