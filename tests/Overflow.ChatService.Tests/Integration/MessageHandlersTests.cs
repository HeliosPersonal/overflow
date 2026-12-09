using Overflow.ChatService.Features.Messages.Commands;
using Overflow.ChatService.Features.Messages.Queries;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class MessageHandlersTests(PostgresFixture pg)
{
    private async Task<(string User, Topic Topic, Message UserMsg, Message Reply)> Seed()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = user, DefaultModelId = FakeModelRegistry.ModelA, CreatedAt = now, UpdatedAt = now };
        var userMsg = new Message { Role = MessageRole.User, Content = "q", CreatedAt = now };
        var reply = new Message
        {
            Role = MessageRole.Assistant, Content = "a", ModelId = FakeModelRegistry.ModelA,
            ParentMessageId = userMsg.Id, CreatedAt = now.AddSeconds(1),
        };
        topic.Messages.AddRange([userMsg, reply]);

        await using var db = pg.CreateDbContext();
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        return (user, topic, userMsg, reply);
    }

    [DockerFact]
    public async Task GetMessages_ReturnsHistoryInOrder_ForOwner()
    {
        var (user, topic, userMsg, reply) = await Seed();
        await using var db = pg.CreateDbContext();

        var result = await new GetMessagesHandler(db).Handle(new GetMessagesQuery(user, topic.Id), default);

        Assert.Equal([userMsg.Id, reply.Id], result.Value.Select(m => m.Id));
    }

    [DockerFact]
    public async Task GetMessages_ForeignTopic_IsNotFound()
    {
        var (_, topic, _, _) = await Seed();
        await using var db = pg.CreateDbContext();

        var result = await new GetMessagesHandler(db).Handle(new GetMessagesQuery("stranger", topic.Id), default);

        Assert.Equal(DomainErrors.TopicNotFound, result.Error);
    }

    [DockerFact]
    public async Task Rate_SetsRating_AndPublishesPreviousAndCurrent()
    {
        var (user, _, _, reply) = await Seed();
        var publisher = new FakePublisher();

        await using (var db = pg.CreateDbContext())
        {
            await new RateMessageHandler(db, publisher, TimeProvider.System)
                .Handle(new RateMessageCommand(user, reply.Id, ChatRating.Up), default);
        }
        await using (var db = pg.CreateDbContext())
        {
            await new RateMessageHandler(db, publisher, TimeProvider.System)
                .Handle(new RateMessageCommand(user, reply.Id, ChatRating.Down), default);
        }

        var events = publisher.Published.Cast<ChatMessageRated>().ToList();
        Assert.Equal(2, events.Count);
        Assert.Equal(((ChatRating?)null, (ChatRating?)ChatRating.Up), (events[0].Previous, events[0].Current));
        Assert.Equal(((ChatRating?)ChatRating.Up, (ChatRating?)ChatRating.Down), (events[1].Previous, events[1].Current));
    }

    [DockerFact]
    public async Task Rate_SameValue_PublishesNothing()
    {
        var (user, _, _, reply) = await Seed();
        var publisher = new FakePublisher();
        await using var db = pg.CreateDbContext();

        await new RateMessageHandler(db, publisher, TimeProvider.System)
            .Handle(new RateMessageCommand(user, reply.Id, null), default);

        Assert.Empty(publisher.Published);
    }

    [DockerFact]
    public async Task Rate_UserMessage_IsRejected_AndForeignIsNotFound()
    {
        var (user, _, userMsg, reply) = await Seed();
        await using var db = pg.CreateDbContext();
        var handler = new RateMessageHandler(db, new FakePublisher(), TimeProvider.System);

        var own = await handler.Handle(new RateMessageCommand(user, userMsg.Id, ChatRating.Up), default);
        var foreign = await handler.Handle(new RateMessageCommand("stranger", reply.Id, ChatRating.Up), default);

        Assert.Equal(DomainErrors.NotAssistantMessage, own.Error);
        Assert.Equal(DomainErrors.MessageNotFound, foreign.Error);
    }
}
