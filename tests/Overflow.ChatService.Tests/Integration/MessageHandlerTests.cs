using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Testing;
using Overflow.ChatService.MessageHandlers;
using Overflow.ChatService.Models;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class MessageHandlerTests(PostgresFixture pg)
{
    private async Task<Topic> SeedExchange(TitleSource source = TitleSource.Default)
    {
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = $"u-{Guid.NewGuid():N}", DefaultModelId = FakeModelRegistry.ModelA, TitleSource = source, CreatedAt = now, UpdatedAt = now };
        var q = new Message { Role = MessageRole.User, Content = "How to cache in Redis?", CreatedAt = now };
        topic.Messages.AddRange([q, new Message { Role = MessageRole.Assistant, Content = "Use FusionCache...", ParentMessageId = q.Id, CreatedAt = now.AddSeconds(1) }]);
        await using var db = pg.CreateDbContext();
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        return topic;
    }

    private static ChatMessageCompleted Completed(Topic t, ChatMessageStatus status = ChatMessageStatus.Completed, bool first = true) =>
        new(Guid.NewGuid(), t.Id, t.UserId, FakeModelRegistry.ModelA, status, 1, 1, false, 10, 5, false, first, DateTime.UtcNow);

    [DockerFact]
    public async Task UserDeleted_RemovesAllTopicsOfUser()
    {
        var topic = await SeedExchange();
        await using var db = pg.CreateDbContext();

        await new UserDeletedHandler(db, new FakeLogger<UserDeletedHandler>()).Handle(new UserDeleted(topic.UserId));

        Assert.False(await db.Topics.AnyAsync(t => t.UserId == topic.UserId));
        Assert.False(await db.Messages.AnyAsync(m => m.TopicId == topic.Id));
    }

    [DockerFact]
    public async Task Title_IsGenerated_ForFirstCompletedExchange()
    {
        var topic = await SeedExchange();
        var client = new FakeChatClient { ResponseText = "\"Redis caching basics.\"" };
        await using var db = pg.CreateDbContext();

        await new TopicTitleHandler(db, new FakeModelRegistry(client), new FakeLogger<TopicTitleHandler>())
            .Handle(Completed(topic), default);

        var stored = await db.Topics.AsNoTracking().SingleAsync(t => t.Id == topic.Id);
        Assert.Equal(("Redis caching basics", TitleSource.Auto), (stored.Title, stored.TitleSource));
    }

    [DockerFact]
    public async Task Title_IsNotTouched_WhenUserRenamed_OrNotFirst_OrFailed()
    {
        var renamed = await SeedExchange(TitleSource.User);
        var later = await SeedExchange();
        var failed = await SeedExchange();
        var client = new FakeChatClient { ResponseText = "Should not apply" };

        await using var db = pg.CreateDbContext();
        var handler = new TopicTitleHandler(db, new FakeModelRegistry(client), new FakeLogger<TopicTitleHandler>());
        await handler.Handle(Completed(renamed), default);
        await handler.Handle(Completed(later, first: false), default);
        await handler.Handle(Completed(failed, ChatMessageStatus.Failed), default);

        var titles = await db.Topics.AsNoTracking()
            .Where(t => t.Id == renamed.Id || t.Id == later.Id || t.Id == failed.Id)
            .Select(t => t.Title).ToListAsync();
        Assert.All(titles, t => Assert.Equal(Topic.DefaultTitle, t));
    }

    [DockerFact]
    public async Task Title_DoesNotOverwrite_RenameMadeWhileModelWasThinking()
    {
        var topic = await SeedExchange();
        var client = new FakeChatClient
        {
            ResponseText = "Auto title",
            OnResponse = async () =>
            {
                await using var other = pg.CreateDbContext();
                await other.Topics.Where(t => t.Id == topic.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Title, "My own name").SetProperty(t => t.TitleSource, TitleSource.User));
            },
        };
        await using var db = pg.CreateDbContext();

        await new TopicTitleHandler(db, new FakeModelRegistry(client), new FakeLogger<TopicTitleHandler>())
            .Handle(Completed(topic), default);

        await using var verify = pg.CreateDbContext();
        var stored = await verify.Topics.AsNoTracking().SingleAsync(t => t.Id == topic.Id);
        Assert.Equal(("My own name", TitleSource.User), (stored.Title, stored.TitleSource));
    }

    [DockerFact]
    public async Task Title_IsGenerated_WhenFirstUserMessageHadNoReply()
    {
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = $"u-{Guid.NewGuid():N}", DefaultModelId = FakeModelRegistry.ModelA, CreatedAt = now, UpdatedAt = now };
        var q1 = new Message { Role = MessageRole.User, Content = "first, failed", CreatedAt = now };
        var q2 = new Message { Role = MessageRole.User, Content = "retry", CreatedAt = now.AddSeconds(1) };
        topic.Messages.AddRange([q1, q2, new Message { Role = MessageRole.Assistant, Content = "answer", ParentMessageId = q2.Id, CreatedAt = now.AddSeconds(2) }]);
        await using (var seed = pg.CreateDbContext())
        {
            seed.Topics.Add(topic);
            await seed.SaveChangesAsync();
        }

        await using var db = pg.CreateDbContext();
        await new TopicTitleHandler(db, new FakeModelRegistry(new FakeChatClient { ResponseText = "Retry topic" }), new FakeLogger<TopicTitleHandler>())
            .Handle(Completed(topic), default);

        var stored = await db.Topics.AsNoTracking().SingleAsync(t => t.Id == topic.Id);
        Assert.Equal("Retry topic", stored.Title);
    }
}
