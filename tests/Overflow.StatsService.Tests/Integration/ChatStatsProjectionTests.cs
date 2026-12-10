using Overflow.Contracts;
using Overflow.StatsService.Models;
using Overflow.StatsService.Tests.Infrastructure;

namespace Overflow.StatsService.Tests.Integration;

[Collection(MartenCollection.Name)]
public class ChatStatsProjectionTests(MartenFixture fx)
{
    private async Task Append(string stream, object evt)
    {
        await using var s = fx.Store.LightweightSession();
        s.Events.Append(stream, evt);
        await s.SaveChangesAsync();
    }

    [DockerFact]
    public async Task Completed_UpdatesUserModelGlobalAndDau()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 3, 1, 10, 0, 0, DateTimeKind.Utc);
        var (day, slot) = ChatStatsIds.SlotOf(at);

        await Append(user, TestEvents.Completed(user, model, prompt: 10, completion: 20, latencyMs: 1_200, at: at));
        await Append(user, TestEvents.Completed(user, model, prompt: 1, completion: 2, latencyMs: 100, at: at));

        await using var q = fx.Store.QuerySession();
        var u = await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, day, slot));
        var m = await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily(model, day, slot));
        var g = await q.LoadAsync<GlobalDailyStats>(ChatStatsIds.GlobalDaily(day, slot));
        var dau = await q.LoadAsync<DailyActiveUser>(ChatStatsIds.ActiveUser(user, day, slot));

        Assert.NotNull(u);
        Assert.Equal(2, u.Messages);
        Assert.Equal(11, u.PromptTokens);
        Assert.Equal(2, u.ByModel[model]);
        Assert.NotNull(m);
        Assert.Equal(2, m.Completed);
        Assert.Equal(2, m.LatencyBuckets.Sum());
        Assert.NotNull(g);
        Assert.Equal(2, g.Messages);
        Assert.NotNull(dau);
        Assert.Equal(user, dau.UserId);
    }

    [DockerFact]
    public async Task TopicCreated_UpdatesUserAndGlobal()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 3, 2, 8, 0, 0, DateTimeKind.Utc);
        var (day, slot) = ChatStatsIds.SlotOf(at);

        await Append(user, TestEvents.TopicCreated(user, at: at));

        await using var q = fx.Store.QuerySession();
        Assert.Equal(1, (await q.LoadAsync<UserDailyChatStats>(ChatStatsIds.UserDaily(user, day, slot)))!.TopicsCreated);
        Assert.Equal(1, (await q.LoadAsync<GlobalDailyStats>(ChatStatsIds.GlobalDaily(day, slot)))!.TopicsCreated);
    }

    [DockerFact]
    public async Task Rated_AppliesMinusPreviousPlusCurrent_OnRatingDay()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 3, 3, 8, 0, 0, DateTimeKind.Utc);
        var (day, slot) = ChatStatsIds.SlotOf(at);

        await Append(user, TestEvents.Rated(null, ChatRating.Up, user, model, at));
        await Append(user, TestEvents.Rated(ChatRating.Up, ChatRating.Down, user, model, at));

        await using var q = fx.Store.QuerySession();
        var m = await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily(model, day, slot));
        Assert.NotNull(m);
        Assert.Equal(0, m.Up);
        Assert.Equal(1, m.Down);
    }

    [DockerFact]
    public async Task Rated_WithEmptyModelId_IsStoredAsUnknown()
    {
        var at = new DateTime(2031, 3, 4, 8, 0, 0, DateTimeKind.Utc);

        await Append($"u-{Guid.NewGuid():N}", TestEvents.Rated(null, ChatRating.Up, model: "", at: at));

        await using var q = fx.Store.QuerySession();
        var m = await q.LoadAsync<ModelDailyStats>(ChatStatsIds.ModelDaily("unknown", new DateOnly(2031, 3, 4), 32));
        Assert.NotNull(m);
        Assert.Equal("unknown", m.ModelId);
        Assert.Equal(1, m.Up);
    }

    [DockerFact]
    public async Task ModelDocument_StoredWithoutVisibleReplies_LoadsAndIsSeededOnNextWrite()
    {
        var user = $"u-{Guid.NewGuid():N}";
        var model = $"m-{Guid.NewGuid():N}";
        var at = new DateTime(2031, 3, 2, 10, 0, 0, DateTimeKind.Utc);
        var id = ChatStatsIds.ModelDaily(model, new DateOnly(2031, 3, 2), 40);

        await Append(user, TestEvents.Completed(user, model, at: at));
        await Append(user, TestEvents.Completed(user, model, at: at));

        // Simulate a document written by the previous version: strip the new property from the stored JSON.
        await using (var conn = new Npgsql.NpgsqlConnection(fx.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new Npgsql.NpgsqlCommand(
                "update public.mt_doc_modeldailystats set data = data - 'VisibleReplies' - 'visibleReplies' where id = @id", conn);
            cmd.Parameters.AddWithValue("id", id);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        await using (var q = fx.Store.QuerySession())
        {
            var legacy = await q.LoadAsync<ModelDailyStats>(id);
            Assert.NotNull(legacy);
            Assert.Null(legacy.VisibleReplies);
            Assert.Equal(2, legacy.Completed);
        }

        await Append(user, TestEvents.Completed(user, model, at: at));

        await using var q2 = fx.Store.QuerySession();
        var after = await q2.LoadAsync<ModelDailyStats>(id);
        Assert.Equal(3, after!.VisibleReplies);
        Assert.Equal(3, after.Completed);
    }
}
