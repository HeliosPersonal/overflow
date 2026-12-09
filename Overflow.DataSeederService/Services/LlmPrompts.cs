namespace Overflow.DataSeederService.Services;

internal static class LlmPrompts
{
    internal static (string System, string User) BuildAnswerPrompt(
        string title, string content, List<string> tags)
    {
        const string system = """
                              You are an experienced software developer providing technical help.

                              Rules:
                              - Respond with ONLY valid JSON — no markdown, no fences, no extra text
                              - Keep the ENTIRE response under 800 tokens
                              - explanation: 1-2 sentences max, directly answering the question
                              - points: 2-4 key points, highlights, or steps relevant to the question; empty array [] if none needed
                              - code_snippet: under 15 lines, no boilerplate; empty string if not applicable
                              - language: programming language of code_snippet; empty string if no code
                              """;

        var tagsHint = tags.Count > 0 ? $"\nTags: {string.Join(", ", tags)}" : "";

        var user = $$"""
                     Question: {{title}}{{tagsHint}}

                     {{content}}

                     Respond in this exact JSON format:
                     {
                       "explanation": "Direct answer or brief explanation",
                       "points": ["Point 1", "Point 2"],
                       "code_snippet": "",
                       "language": ""
                     }
                     """;

        return (system, user);
    }
}
