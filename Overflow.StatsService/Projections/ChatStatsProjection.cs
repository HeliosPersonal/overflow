using JasperFx.Events;
using Marten;
using Marten.Events.Projections;
using Overflow.Contracts;
using Overflow.StatsService.Features.Chat;
using Overflow.StatsService.Models;

namespace Overflow.StatsService.Projections;

public partial class ChatStatsProjection : EventProjection
{
    // Marten discovers Project(IEvent<T>, IDocumentOperations, CancellationToken) by convention.
    public async Task Project(IEvent<ChatMessageCompleted> ev, IDocumentOperations ops, CancellationToken ct)
    {
        var e = ev.Data;
        var (day, slot) = ChatStatsIds.SlotOf(e.Completed);
        var modelKey = ChatStatsIds.ModelKey(e.ModelId);

        var user = await LoadOr(ops, ChatStatsIds.UserDaily(e.UserId, day, slot), ct,
            id => new UserDailyChatStats { Id = id, UserId = e.UserId, Date = day, Slot = slot });
        ChatStatsApplier.Apply(user, e);
        ops.Store(user);

        var model = await LoadOr(ops, ChatStatsIds.ModelDaily(modelKey, day, slot), ct,
            id => new ModelDailyStats { Id = id, ModelId = modelKey, Date = day, Slot = slot });
        ChatStatsApplier.Apply(model, e);
        ops.Store(model);

        var global = await LoadOr(ops, ChatStatsIds.GlobalDaily(day, slot), ct,
            id => new GlobalDailyStats { Id = id, Date = day, Slot = slot });
        ChatStatsApplier.Apply(global, e);
        ops.Store(global);

        // Blind upsert: the marker carries no counters.
        ops.Store(new DailyActiveUser { Id = ChatStatsIds.ActiveUser(e.UserId, day, slot), UserId = e.UserId, Date = day, Slot = slot });
    }

    public async Task Project(IEvent<ChatTopicCreated> ev, IDocumentOperations ops, CancellationToken ct)
    {
        var e = ev.Data;
        var (day, slot) = ChatStatsIds.SlotOf(e.Created);

        var user = await LoadOr(ops, ChatStatsIds.UserDaily(e.UserId, day, slot), ct,
            id => new UserDailyChatStats { Id = id, UserId = e.UserId, Date = day, Slot = slot });
        ChatStatsApplier.Apply(user, e);
        ops.Store(user);

        var global = await LoadOr(ops, ChatStatsIds.GlobalDaily(day, slot), ct,
            id => new GlobalDailyStats { Id = id, Date = day, Slot = slot });
        ChatStatsApplier.Apply(global, e);
        ops.Store(global);
    }

    public async Task Project(IEvent<ChatMessageRated> ev, IDocumentOperations ops, CancellationToken ct)
    {
        var e = ev.Data;
        var (day, slot) = ChatStatsIds.SlotOf(e.Rated);
        var modelKey = ChatStatsIds.ModelKey(e.ModelId);

        var model = await LoadOr(ops, ChatStatsIds.ModelDaily(modelKey, day, slot), ct,
            id => new ModelDailyStats { Id = id, ModelId = modelKey, Date = day, Slot = slot });
        ChatStatsApplier.Apply(model, e);
        ops.Store(model);
    }

    private static async Task<T> LoadOr<T>(IDocumentOperations ops, string id, CancellationToken ct, Func<string, T> create)
        where T : notnull =>
        await ops.LoadAsync<T>(id, ct) ?? create(id);
}
