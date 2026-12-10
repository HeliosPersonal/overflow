using JasperFx.Events;
using JasperFx.Events.Projections;
using Marten;
using Overflow.Contracts;
using Overflow.StatsService.Models;
using Overflow.StatsService.Projections;

namespace Overflow.StatsService.Extensions;

public static class ChatStatsMartenExtensions
{
    /// <summary>Chat statistics: event types, document indexes and the inline projection. Shared by Program and tests.</summary>
    public static StoreOptions ConfigureChatStats(this StoreOptions opts)
    {
        opts.Events.StreamIdentity = StreamIdentity.AsString;
        opts.Events.AddEventType<ChatMessageCompleted>();
        opts.Events.AddEventType<ChatTopicCreated>();
        opts.Events.AddEventType<ChatTopicDeleted>();
        opts.Events.AddEventType<ChatMessageRated>();

        opts.Schema.For<UserDailyChatStats>().Index(x => x.UserId).Index(x => x.Date);
        opts.Schema.For<ModelDailyStats>().Index(x => x.Date);
        opts.Schema.For<DailyActiveUser>().Index(x => x.UserId).Index(x => x.Date);
        opts.Schema.For<GlobalDailyStats>().Index(x => x.Date);
        opts.Schema.For<ProcessedMessage>();
        opts.Schema.For<StatsSchemaMarker>();

        opts.Projections.Add(new ChatStatsProjection(), ProjectionLifecycle.Inline);
        return opts;
    }
}
