using Microsoft.Extensions.AI;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Llm;

public static class ContextBuilder
{
    public const int PerMessageOverheadTokens = 4;

    /// <param name="history">Topic messages ordered by CreatedAt, ending with the user message to answer.</param>
    public static IReadOnlyList<ChatMessage> Build(
        IReadOnlyList<Message> history, string systemPrompt, int contextWindow, int reserveTokens)
    {
        var turns = CollapseVariants(history);
        var budget = contextWindow - reserveTokens - TokenEstimator.Estimate(systemPrompt) - PerMessageOverheadTokens;

        var picked = new List<Message>();
        for (var i = turns.Count - 1; i >= 0; i--)
        {
            var cost = TokenEstimator.Estimate(turns[i].Content) + PerMessageOverheadTokens;
            if (picked.Count > 0 && cost > budget)
            {
                break;
            }

            picked.Add(turns[i]);
            budget -= cost;
        }

        picked.Reverse();

        // Trimming may cut between a user turn and its reply; many chat templates expect the first turn to be a user's.
        while (picked.Count > 1 && picked[0].Role == MessageRole.Assistant)
        {
            picked.RemoveAt(0);
        }

        var result = new List<ChatMessage>(picked.Count + 1) { new(ChatRole.System, systemPrompt) };
        result.AddRange(picked.Select(m =>
            new ChatMessage(m.Role == MessageRole.Assistant ? ChatRole.Assistant : ChatRole.User, m.Content)));
        return result;
    }

    /// <summary>User messages plus, per user message, only the latest non-empty assistant reply.</summary>
    internal static List<Message> CollapseVariants(IReadOnlyList<Message> history)
    {
        var latestReplyByParent = history
            .Where(m => m.Role == MessageRole.Assistant && m.ParentMessageId is not null && !string.IsNullOrWhiteSpace(m.Content))
            .GroupBy(m => m.ParentMessageId!.Value)
            .ToDictionary(g => g.Key, g => g.MaxBy(m => m.CreatedAt)!.Id);

        return history
            .Where(m => m.Role == MessageRole.User
                        || (m.Role == MessageRole.Assistant
                            && m.ParentMessageId is { } parent
                            && latestReplyByParent.TryGetValue(parent, out var keepId)
                            && keepId == m.Id))
            .OrderBy(m => m.CreatedAt)
            .ToList();
    }
}
