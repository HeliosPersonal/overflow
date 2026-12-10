using Marten;
using Microsoft.Extensions.DependencyInjection;
using Overflow.ChatService.Models;
using Overflow.Contracts;
using Overflow.StatsService.Infrastructure;
using Overflow.StatsService.MessageHandlers;

namespace Overflow.IntegrationTests.Infrastructure;

public static class ChatSeed
{
    public static string NewUser() => $"u-{Guid.NewGuid():N}";

    /// <summary>A topic with one user message and one assistant reply, straight into ChatService's database.</summary>
    public static async Task<(Topic Topic, Message UserMessage, Message Reply)> TopicWithExchangeAsync(
        MessagingFixture fx, string userId, string modelId = FakeModelRegistry.ModelId)
    {
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = userId, DefaultModelId = modelId, CreatedAt = now, UpdatedAt = now };
        var user = new Message { Role = MessageRole.User, Content = "What is Wolverine?", CreatedAt = now };
        var reply = new Message
        {
            Role = MessageRole.Assistant, Content = "A messaging library.", ModelId = modelId,
            ParentMessageId = user.Id, CreatedAt = now.AddSeconds(1),
        };
        topic.Messages.AddRange([user, reply]);

        await using var db = fx.NewChatDb();
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        return (topic, user, reply);
    }

    public static ChatMessageCompleted Completed(string userId, Guid topicId, string modelId = FakeModelRegistry.ModelId,
        bool firstExchange = false) =>
        new(Guid.NewGuid(), topicId, userId, modelId, ChatMessageStatus.Completed, PromptTokens: 11, CompletionTokens: 22,
            TokensEstimated: false, LatencyMs: 300, TtftMs: 50, IsRegenerate: false, IsFirstExchange: firstExchange,
            Completed: DateTime.UtcNow);

    /// <summary>Gives the user chat statistics by running StatsService's own intake handler.</summary>
    public static async Task StatsDataAsync(MessagingFixture fx, string userId, string modelId)
    {
        await using var scope = fx.Stats.Services.CreateAsyncScope();
        await ChatEventsHandler.Handle(Completed(userId, Guid.NewGuid(), modelId),
            new Wolverine.Envelope { Id = Guid.NewGuid() },
            scope.ServiceProvider.GetRequiredService<IDocumentSession>(),
            scope.ServiceProvider.GetRequiredService<StatsWriteGate>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ChatEventsHandler>.Instance, default);
    }
}
