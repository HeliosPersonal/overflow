using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Commands;
using Overflow.ChatService.Features.Topics.Commands;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.Contracts;
using Overflow.IntegrationTests.Infrastructure;
using Overflow.StatsService.Models;

namespace Overflow.IntegrationTests.Events;

/// <summary>
/// ChatTopicCreated / ChatTopicDeleted / ChatMessageRated: published by ChatService's real command handlers (through
/// the real outbox publisher), consumed only by StatsService (ChatEventsHandler, appended to the user's stream and
/// projected inline).
/// </summary>
[Collection(MessagingCollection.Name)]
public class ChatTopicAndRatingEventTests(MessagingFixture fx)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [DockerFact]
    public async Task ChatTopicCreated_from_CreateTopicHandler_reaches_StatsService()
    {
        var user = ChatSeed.NewUser();
        await using var scope = fx.Chat.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var result = await new CreateTopicHandler(sp.GetRequiredService<ChatDbContext>(), sp.GetRequiredService<IModelRegistry>(),
                sp.GetRequiredService<ITransactionalPublisher>(),
                Options.Create(new Overflow.ChatService.Options.ChatServiceOptions()), TimeProvider.System)
            .Handle(new CreateTopicCommand(user, null), default);
        Assert.True(result.IsSuccess);

        await Eventually.AssertAsync(async () =>
        {
            await using var q = fx.StatsStore.QuerySession();
            var stored = Assert.IsType<ChatTopicCreated>(Assert.Single(await q.Events.FetchStreamAsync(user)).Data);
            Assert.Equal(result.Value.Id, stored.TopicId);
            Assert.Equal(FakeModelRegistry.ModelId, stored.ModelId);
            Assert.Equal(1, (await q.Query<UserDailyChatStats>().Where(x => x.UserId == user && x.Date == Today).ToListAsync()).Sum(x => x.TopicsCreated));
        });
    }

    [DockerFact]
    public async Task ChatTopicDeleted_from_DeleteTopicHandler_reaches_StatsService()
    {
        var user = ChatSeed.NewUser();
        var (topic, _, _) = await ChatSeed.TopicWithExchangeAsync(fx, user);
        await using var scope = fx.Chat.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var result = await new DeleteTopicHandler(sp.GetRequiredService<ChatDbContext>(),
            sp.GetRequiredService<ITransactionalPublisher>(), TimeProvider.System).Handle(new DeleteTopicCommand(user, topic.Id), default);
        Assert.True(result.IsSuccess);

        await Eventually.AssertAsync(async () =>
        {
            await using var q = fx.StatsStore.QuerySession();
            var stored = Assert.IsType<ChatTopicDeleted>(Assert.Single(await q.Events.FetchStreamAsync(user)).Data);
            Assert.Equal(topic.Id, stored.TopicId);
        });
    }

    [DockerFact]
    public async Task ChatMessageRated_from_RateMessageHandler_reaches_StatsService()
    {
        var user = ChatSeed.NewUser();
        var model = $"m-{Guid.NewGuid():N}";
        var (_, _, reply) = await ChatSeed.TopicWithExchangeAsync(fx, user, model);
        await using var scope = fx.Chat.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var result = await new RateMessageHandler(sp.GetRequiredService<ChatDbContext>(),
            sp.GetRequiredService<ITransactionalPublisher>(), TimeProvider.System)
            .Handle(new RateMessageCommand(user, reply.Id, ChatRating.Up), default);
        Assert.True(result.IsSuccess);

        await Eventually.AssertAsync(async () =>
        {
            await using var q = fx.StatsStore.QuerySession();
            var stored = Assert.IsType<ChatMessageRated>(Assert.Single(await q.Events.FetchStreamAsync(user)).Data);
            Assert.Equal(reply.Id, stored.MessageId);
            Assert.Null(stored.Previous);
            Assert.Equal(ChatRating.Up, stored.Current); // nullable enum survives the round trip
            Assert.Equal(1, (await q.Query<ModelDailyStats>().Where(x => x.ModelId == model && x.Date == Today).ToListAsync()).Sum(x => x.Up));
        });
    }
}
