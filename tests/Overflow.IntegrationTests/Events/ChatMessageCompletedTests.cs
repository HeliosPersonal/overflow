using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Overflow.ChatService.Data;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Models;
using Overflow.Contracts;
using Overflow.IntegrationTests.Infrastructure;
using Overflow.StatsService.Models;

namespace Overflow.IntegrationTests.Events;

/// <summary>
/// ChatMessageCompleted: published by ChatService through the durable outbox (WolverineTransactionalPublisher);
/// handled by ChatService (TopicTitleHandler) AND StatsService (ChatEventsHandler). This is the event whose
/// local-handler routing bug once starved StatsService.
/// </summary>
[Collection(MessagingCollection.Name)]
public class ChatMessageCompletedTests(MessagingFixture fx)
{
    private async Task PublishViaOutboxAsync(ChatMessageCompleted evt)
    {
        await using var scope = fx.Chat.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        await scope.ServiceProvider.GetRequiredService<ITransactionalPublisher>()
            .SaveAndPublishAsync(db, [evt], CancellationToken.None);
    }

    [DockerFact]
    public async Task ChatService_to_ChatService_TopicTitleHandler_names_the_topic()
    {
        var user = ChatSeed.NewUser();
        var (topic, _, _) = await ChatSeed.TopicWithExchangeAsync(fx, user);

        await PublishViaOutboxAsync(ChatSeed.Completed(user, topic.Id, firstExchange: true));

        await Eventually.AssertAsync(async () =>
        {
            await using var db = fx.NewChatDb();
            var stored = await db.Topics.AsNoTracking().SingleAsync(t => t.Id == topic.Id);
            Assert.Equal(FakeModelRegistry.Title, stored.Title);
            Assert.Equal(TitleSource.Auto, stored.TitleSource);
        });
    }

    [DockerFact]
    public async Task ChatService_to_StatsService_appends_event_and_updates_projections()
    {
        var user = ChatSeed.NewUser();
        var model = $"m-{Guid.NewGuid():N}";
        var evt = ChatSeed.Completed(user, Guid.NewGuid(), model);

        await PublishViaOutboxAsync(evt);

        var (day, slot) = ChatStatsIds.SlotOf(evt.Completed);
        await Eventually.AssertAsync(async () =>
        {
            await using var q = fx.StatsStore.QuerySession();
            var daily = await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, day, slot));
            Assert.NotNull(daily);
            Assert.Equal(1, daily.Messages);
            Assert.Equal(11, daily.PromptTokens);
            Assert.Equal(22, daily.CompletionTokens);
            Assert.Equal(1, daily.ByModel[model]);

            var modelDaily = await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily(model, day, slot));
            Assert.Equal(1, modelDaily!.Completed);
            Assert.NotNull(await q.LoadAsync<DailyActiveUser>(ChatStatsIds.ActiveUser(user, day, slot)));

            var stream = await q.Events.FetchStreamAsync(user);
            var stored = Assert.IsType<ChatMessageCompleted>(Assert.Single(stream).Data);
            Assert.Equal(evt.MessageId, stored.MessageId);
            Assert.Equal(ChatMessageStatus.Completed, stored.Status); // enum survives the Rabbit round trip
        });
    }

    [DockerFact]
    public async Task One_publish_reaches_both_consuming_services()
    {
        var user = ChatSeed.NewUser();
        var (topic, _, _) = await ChatSeed.TopicWithExchangeAsync(fx, user);

        await PublishViaOutboxAsync(ChatSeed.Completed(user, topic.Id, firstExchange: true));

        await Eventually.AssertAsync(async () =>
        {
            await using var db = fx.NewChatDb();
            Assert.Equal(TitleSource.Auto, (await db.Topics.AsNoTracking().SingleAsync(t => t.Id == topic.Id)).TitleSource);
            await using var q = fx.StatsStore.QuerySession();
            Assert.Single(await q.Events.FetchStreamAsync(user));
        });
    }
}
