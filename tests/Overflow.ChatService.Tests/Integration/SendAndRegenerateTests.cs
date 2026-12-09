using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Commands;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Tests.Integration;

[Collection(PostgresCollection.Name)]
public class SendAndRegenerateTests(PostgresFixture pg)
{
    private readonly FakeChatClient _client = new() { Stream = ct => FakeChatClient.Updates(ct, "ok") };
    private readonly FakeRateLimiter _limiter = new();
    private readonly FakeGenerationLock _lock = new();
    private readonly FakePublisher _publisher = new();
    private static readonly IOptions<ChatServiceOptions> Opts =
        Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { MaxMessageChars = 50 });

    private async Task<Topic> SeedTopic()
    {
        var now = DateTime.UtcNow;
        var topic = new Topic { UserId = $"u-{Guid.NewGuid():N}", DefaultModelId = FakeModelRegistry.ModelA, CreatedAt = now, UpdatedAt = now };
        await using var db = pg.CreateDbContext();
        db.Topics.Add(topic);
        await db.SaveChangesAsync();
        return topic;
    }

    private FakeModelRegistry Models() => new(_client);
    private GenerationRunner Runner(ChatDbContext db) =>
        new(db, Models(), _publisher, Opts, TimeProvider.System, new FakeLogger<GenerationRunner>());
    private SendMessageHandler Send(ChatDbContext db) => new(db, Models(), _limiter, _lock, Runner(db), Opts, TimeProvider.System);
    private RegenerateMessageHandler Regen(ChatDbContext db) => new(db, Models(), _limiter, _lock, Runner(db), Opts);

    private static async Task<List<ChatStreamEvent>> Drain(IAsyncEnumerable<ChatStreamEvent> s)
    {
        var list = new List<ChatStreamEvent>();
        await foreach (var e in s)
        {
            list.Add(e);
        }
        return list;
    }

    [DockerFact]
    public async Task Send_PersistsUserMessage_StreamsReply_AndMarksFirstExchange()
    {
        var topic = await SeedTopic();
        await using var db = pg.CreateDbContext();

        var result = await Send(db).Handle(new SendMessageCommand(topic.UserId, topic.Id, "  hello  ", null), default);
        var events = await Drain(result.Value);

        Assert.Equal("done", events[^1].Event);
        await using var read = pg.CreateDbContext();
        var msgs = await read.Messages.Where(m => m.TopicId == topic.Id).OrderBy(m => m.CreatedAt).ToListAsync();
        Assert.Equal([MessageRole.User, MessageRole.Assistant], msgs.Select(m => m.Role));
        Assert.Equal("hello", msgs[0].Content);
        Assert.True(Assert.IsType<ChatMessageCompleted>(_publisher.Published.Single()).IsFirstExchange);
        Assert.Equal(1, _lock.Released);
    }

    [DockerFact]
    public async Task Send_SwitchingModel_UpdatesTopicDefault()
    {
        var topic = await SeedTopic();
        await using var db = pg.CreateDbContext();

        var result = await Send(db).Handle(new SendMessageCommand(topic.UserId, topic.Id, "hi", FakeModelRegistry.ModelB), default);
        await Drain(result.Value);

        await using var read = pg.CreateDbContext();
        Assert.Equal(FakeModelRegistry.ModelB, (await read.Topics.SingleAsync(t => t.Id == topic.Id)).DefaultModelId);
    }

    [DockerFact]
    public async Task Send_ReturnedStreamNeverStarted_ReleasesLeaseOnDispose()
    {
        var topic = await SeedTopic();
        await using var db = pg.CreateDbContext();

        var result = await Send(db).Handle(new SendMessageCommand(topic.UserId, topic.Id, "hi", null), default);
        Assert.Equal(0, _lock.Released);

        await ((IAsyncDisposable)result.Value).DisposeAsync(); // as SseResults does when the request is aborted early
        await ((IAsyncDisposable)result.Value).DisposeAsync();

        Assert.Equal(1, _lock.Released);
    }

    [DockerFact]
    public async Task Send_Validation_RateLimit_Lock_Ownership()
    {
        var topic = await SeedTopic();
        await using var db = pg.CreateDbContext();
        var handler = Send(db);

        Assert.Equal(DomainErrors.ContentRequired, (await handler.Handle(new(topic.UserId, topic.Id, "   ", null), default)).Error);
        Assert.Equal(DomainErrors.ContentTooLong, (await handler.Handle(new(topic.UserId, topic.Id, new string('x', 51), null), default)).Error);
        Assert.Equal(DomainErrors.UnknownModel, (await handler.Handle(new(topic.UserId, topic.Id, "hi", "nope"), default)).Error);
        Assert.Equal(DomainErrors.TopicNotFound, (await handler.Handle(new("stranger", topic.Id, "hi", null), default)).Error);

        _limiter.Next = new RateLimitDecision(false, TimeSpan.FromSeconds(7));
        var limited = await handler.Handle(new(topic.UserId, topic.Id, "hi", null), default);
        Assert.Equal(ChatErrorKind.RateLimited, limited.Error.Kind);
        Assert.Equal(TimeSpan.FromSeconds(7), limited.Error.RetryAfter);

        _limiter.Next = new RateLimitDecision(true, TimeSpan.Zero);
        _lock.Busy = true;
        Assert.Equal(DomainErrors.GenerationInProgress, (await handler.Handle(new(topic.UserId, topic.Id, "hi", null), default)).Error);

        Assert.False(await db.Messages.AnyAsync(m => m.TopicId == topic.Id));
    }

    [DockerFact]
    public async Task Regenerate_AddsSecondVariant_WithSameParent()
    {
        var topic = await SeedTopic();
        Guid userMessageId;
        await using (var db = pg.CreateDbContext())
        {
            var events = await Drain((await Send(db).Handle(new(topic.UserId, topic.Id, "q", null), default)).Value);
            userMessageId = ((StartData)events[0].Data).UserMessageId;
        }

        _client.Stream = ct => FakeChatClient.Updates(ct, "better");
        await using (var db = pg.CreateDbContext())
        {
            var result = await Regen(db).Handle(
                new RegenerateMessageCommand(topic.UserId, topic.Id, userMessageId, FakeModelRegistry.ModelB), default);
            await Drain(result.Value);
        }

        await using var read = pg.CreateDbContext();
        var replies = await read.Messages.Where(m => m.ParentMessageId == userMessageId).OrderBy(m => m.CreatedAt).ToListAsync();
        Assert.Equal(["ok", "better"], replies.Select(r => r.Content));
        Assert.Equal(FakeModelRegistry.ModelB, replies[1].ModelId);
        var last = _publisher.Published.OfType<ChatMessageCompleted>().Last();
        Assert.True(last.IsRegenerate);
        Assert.False(last.IsFirstExchange);
    }

    [DockerFact]
    public async Task Regenerate_OlderTurn_IsRejected()
    {
        var topic = await SeedTopic();
        Guid firstUserMessage;
        await using (var db = pg.CreateDbContext())
        {
            var events = await Drain((await Send(db).Handle(new(topic.UserId, topic.Id, "one", null), default)).Value);
            firstUserMessage = ((StartData)events[0].Data).UserMessageId;
        }
        await using (var db = pg.CreateDbContext())
        {
            await Drain((await Send(db).Handle(new(topic.UserId, topic.Id, "two", null), default)).Value);
        }

        await using var db2 = pg.CreateDbContext();
        var result = await Regen(db2).Handle(new RegenerateMessageCommand(topic.UserId, topic.Id, firstUserMessage, null), default);
        Assert.Equal(DomainErrors.NotLatestTurn, result.Error);
    }
}
