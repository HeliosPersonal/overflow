using Microsoft.Extensions.AI;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Tests.Unit;

public class ContextBuilderTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static Message User(string text, int minute) =>
        new() { Role = MessageRole.User, Content = text, CreatedAt = T0.AddMinutes(minute) };

    private static Message Assistant(string text, Guid parent, int minute) =>
        new() { Role = MessageRole.Assistant, Content = text, ParentMessageId = parent, CreatedAt = T0.AddMinutes(minute) };

    [Fact]
    public void TokenEstimator_UsesFourCharsPerToken_RoundingUp()
    {
        Assert.Equal(0, TokenEstimator.Estimate(""));
        Assert.Equal(1, TokenEstimator.Estimate("abc"));
        Assert.Equal(2, TokenEstimator.Estimate("abcde"));
    }

    [Fact]
    public void Build_StartsWithSystemPrompt_ThenHistoryInOrder()
    {
        var u1 = User("hi", 0);
        var a1 = Assistant("hello", u1.Id, 1);
        var u2 = User("how are you?", 2);

        var ctx = ContextBuilder.Build([u1, a1, u2], "SYS", contextWindow: 10_000, reserveTokens: 0);

        Assert.Equal([ChatRole.System, ChatRole.User, ChatRole.Assistant, ChatRole.User], ctx.Select(m => m.Role));
        Assert.Equal(["SYS", "hi", "hello", "how are you?"], ctx.Select(m => m.Text));
    }

    [Fact]
    public void Build_KeepsOnlyLatestVariantOfRegeneratedAnswer()
    {
        var u1 = User("q", 0);
        var old = Assistant("first try", u1.Id, 1);
        var latest = Assistant("second try", u1.Id, 2);
        var u2 = User("follow-up", 3);

        var ctx = ContextBuilder.Build([u1, old, latest, u2], "S", 10_000, 0);

        Assert.DoesNotContain(ctx, m => m.Text == "first try");
        Assert.Contains(ctx, m => m.Text == "second try");
    }

    [Fact]
    public void Build_DropsEmptyAssistantMessages()
    {
        var u1 = User("q", 0);
        var empty = Assistant("", u1.Id, 1);
        var u2 = User("again", 2);

        var ctx = ContextBuilder.Build([u1, empty, u2], "S", 10_000, 0);

        Assert.Equal(3, ctx.Count); // system + 2 users
    }

    [Fact]
    public void Build_TrimsOldestMessagesToFitBudget()
    {
        var old = User(new string('a', 400), 0);   // 100 tokens + 4 overhead
        var recent = User(new string('b', 40), 1); // 10 tokens + 4 overhead

        // window 40, reserve 0, system "S" = 1 + 4 → budget 35: only `recent` (14) fits
        var ctx = ContextBuilder.Build([old, recent], "S", contextWindow: 40, reserveTokens: 0);

        Assert.Equal(2, ctx.Count);
        Assert.Equal(recent.Content, ctx[1].Text);
    }

    [Fact]
    public void Build_AlwaysKeepsTheLatestMessage_EvenIfOverBudget()
    {
        var huge = User(new string('x', 10_000), 0);

        var ctx = ContextBuilder.Build([huge], "S", contextWindow: 100, reserveTokens: 50);

        Assert.Equal(2, ctx.Count);
        Assert.Equal(huge.Content, ctx[1].Text);
    }

    [Fact]
    public void Build_AfterTrimming_NeverStartsWithAnAssistantMessage()
    {
        var u1 = User(new string('a', 40), 0);          // 10 + 4
        var a1 = Assistant(new string('b', 40), u1.Id, 1); // 10 + 4
        var u2 = User(new string('c', 40), 2);          // 10 + 4

        // budget = 40 - 0 - 1 - 4 = 35 → u2 (14) + a1 (14) fit, u1 does not; a1 must then be dropped
        var ctx = ContextBuilder.Build([u1, a1, u2], "S", contextWindow: 40, reserveTokens: 0);

        Assert.Equal([ChatRole.System, ChatRole.User], ctx.Select(m => m.Role));
        Assert.Equal(u2.Content, ctx[1].Text);
    }
}
