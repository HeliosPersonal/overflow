using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Overflow.Contracts;
using Overflow.IntegrationTests.Infrastructure;
using Overflow.StatsService.Models;
using Wolverine;

namespace Overflow.IntegrationTests.Events;

/// <summary>
/// UserDeleted: published by ProfileService's AdminController via IMessageBus (fire-and-forget, no outbox); handled by
/// ProfileService itself (local handler! must still go through Rabbit), ChatService and StatsService.
/// </summary>
[Collection(MessagingCollection.Name)]
public class UserDeletedTests(MessagingFixture fx)
{
    private async Task PublishFromProfileServiceAsync(string userId)
    {
        await using var scope = fx.Profile.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().PublishAsync(new UserDeleted(userId));
    }

    [DockerFact]
    public async Task ProfileService_to_ChatService_deletes_topics_and_messages_of_that_user_only()
    {
        var victim = ChatSeed.NewUser();
        var bystander = ChatSeed.NewUser();
        var (vTopic, _, _) = await ChatSeed.TopicWithExchangeAsync(fx, victim);
        var (bTopic, _, _) = await ChatSeed.TopicWithExchangeAsync(fx, bystander);

        await PublishFromProfileServiceAsync(victim);

        await Eventually.AssertAsync(async () =>
        {
            await using var db = fx.NewChatDb();
            Assert.False(await db.Topics.AnyAsync(t => t.Id == vTopic.Id));
            Assert.False(await db.Messages.AnyAsync(m => m.TopicId == vTopic.Id)); // cascade
            Assert.True(await db.Topics.AnyAsync(t => t.Id == bTopic.Id));
            Assert.Equal(2, await db.Messages.CountAsync(m => m.TopicId == bTopic.Id));
        });
    }

    [DockerFact]
    public async Task ProfileService_to_StatsService_deletes_personal_docs_and_archives_stream()
    {
        var victim = ChatSeed.NewUser();
        var bystander = ChatSeed.NewUser();
        var model = $"m-{Guid.NewGuid():N}";
        await ChatSeed.StatsDataAsync(fx, victim, model);
        await ChatSeed.StatsDataAsync(fx, bystander, model);
        var day = DateOnly.FromDateTime(DateTime.UtcNow);

        await PublishFromProfileServiceAsync(victim);

        await Eventually.AssertAsync(async () =>
        {
            await using var q = fx.StatsStore.QuerySession();
            Assert.Empty(await Marten.QueryableExtensions.ToListAsync(q.Query<UserDailyChatStats>().Where(x => x.UserId == victim && x.Date == day)));
            Assert.Empty(await Marten.QueryableExtensions.ToListAsync(q.Query<DailyActiveUser>().Where(x => x.UserId == victim && x.Date == day)));
            Assert.Empty(await q.Events.FetchStreamAsync(victim));

            Assert.NotEmpty(await Marten.QueryableExtensions.ToListAsync(q.Query<UserDailyChatStats>().Where(x => x.UserId == bystander && x.Date == day)));
            Assert.Single(await q.Events.FetchStreamAsync(bystander));
            Assert.Equal(2, (await Marten.QueryableExtensions.ToListAsync(q.Query<ModelDailyStats>().Where(x => x.ModelId == model && x.Date == day))).Sum(x => x.Completed)); // aggregates kept
        });
    }

    [DockerFact]
    public async Task ProfileService_to_ProfileService_deletes_profile_and_keycloak_user()
    {
        var victim = Guid.NewGuid().ToString();
        var bystander = Guid.NewGuid().ToString();
        await using (var db = fx.NewProfileDb())
        {
            db.UserProfiles.AddRange(
                new Overflow.ProfileService.Models.UserProfile { Id = victim, DisplayName = "Victim" },
                new Overflow.ProfileService.Models.UserProfile { Id = bystander, DisplayName = "Bystander" });
            await db.SaveChangesAsync();
        }

        await PublishFromProfileServiceAsync(victim);

        await Eventually.AssertAsync(async () =>
        {
            await using var db = fx.NewProfileDb();
            Assert.False(await db.UserProfiles.AnyAsync(p => p.Id == victim));
            Assert.True(await db.UserProfiles.AnyAsync(p => p.Id == bystander));
            Assert.Contains(fx.Keycloak.Requests, r =>
                r.Method == HttpMethod.Delete && r.Path == $"/admin/realms/overflow/users/{victim}");
        });
    }
}
