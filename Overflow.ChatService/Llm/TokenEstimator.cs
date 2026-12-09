namespace Overflow.ChatService.Llm;

/// <summary>Cheap provider-agnostic token estimate (~4 characters per token).</summary>
public static class TokenEstimator
{
    public static int Estimate(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : (int)Math.Ceiling(text.Length / 4.0);
}
