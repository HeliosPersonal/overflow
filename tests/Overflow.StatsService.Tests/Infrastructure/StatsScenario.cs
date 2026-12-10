using Overflow.Contracts;

namespace Overflow.StatsService.Tests.Infrastructure;

/// <summary>
/// One hand-computable data set published through RabbitMQ. "Now" is 2031-01-05 12:00Z.
/// D0 = 2031-01-05, D1 = 2031-01-04, D2 = 2031-01-03, D8 = 2030-12-28 (outside the 7-day public window).
/// Models: A = qwen3.5:4b, B = qwen3:8b. Users: alice, bob, carol. Expected numbers live in the tests.
/// </summary>
public static class StatsScenario
{
    public const string A = "qwen3.5:4b";
    public const string B = "qwen3:8b";

    public static readonly DateTime D0 = new(2031, 1, 5, 0, 0, 0, DateTimeKind.Utc);
    public static readonly DateTime D1 = new(2031, 1, 4, 0, 0, 0, DateTimeKind.Utc);
    public static readonly DateTime D2 = new(2031, 1, 3, 0, 0, 0, DateTimeKind.Utc);
    public static readonly DateTime D8 = new(2030, 12, 28, 0, 0, 0, DateTimeKind.Utc);

    public static ChatMessageCompleted Msg(
        string user, string model, ChatMessageStatus status, int prompt, int completion, int latencyMs, int? ttft,
        DateTime at, Guid? id = null, bool regenerate = false, bool firstExchange = false) =>
        new(id ?? Guid.NewGuid(), Guid.NewGuid(), user, model, status, prompt, completion,
            TokensEstimated: false, latencyMs, ttft, regenerate, firstExchange, at);

    public static ChatTopicCreated Topic(string user, string model, DateTime at) => new(Guid.NewGuid(), user, model, at);

    public static ChatMessageRated Rate(string user, string model, ChatRating? prev, ChatRating? cur, DateTime at) =>
        new(Guid.NewGuid(), user, model, prev, cur, at);

    /// <summary>24 events: 4 topics, 11 completions, 8 ratings, 1 topic deletion.</summary>
    public static List<object> Build()
    {
        var e = new List<object>
        {
            // topics
            Topic("alice", A, D0.AddHours(9)), Topic("alice", B, D0.AddHours(9).AddMinutes(1)),
            Topic("bob", A, D1.AddHours(8)), Topic("carol", B, D8.AddHours(8)),
            new ChatTopicDeleted(Guid.NewGuid(), "alice", D0.AddHours(13)),

            // alice
            Msg("alice", A, ChatMessageStatus.Completed, 100, 200, 600, 200, D0.AddHours(10), firstExchange: true),
            Msg("alice", A, ChatMessageStatus.Completed, 50, 100, 3000, 1500, D0.AddHours(11)),
            Msg("alice", B, ChatMessageStatus.Completed, 10, 20, 100, null, D1.AddHours(23).AddMinutes(59).AddSeconds(59).AddMilliseconds(999)),
            Msg("alice", A, ChatMessageStatus.Stopped, 5, 7, 900, 100, D1),
            Msg("alice", A, ChatMessageStatus.Stopped, 4, 0, 50, null, D0.AddHours(10).AddMinutes(30)),
            Msg("alice", B, ChatMessageStatus.Failed, 8, 0, 20, null, D0.AddHours(10).AddMinutes(40)),
            // bob
            Msg("bob", A, ChatMessageStatus.Completed, 30, 40, 1800, 400, D1.AddHours(9), regenerate: true),
            Msg("bob", B, ChatMessageStatus.Completed, 20, 30, 12000, 3000, D2.AddHours(9)),
            Msg("bob", A, ChatMessageStatus.Completed, 1, 2, 700, 100, D8.AddHours(9)),
            // carol
            Msg("carol", B, ChatMessageStatus.Completed, 15, 25, 500, 250, D0),
            Msg("carol", A, ChatMessageStatus.Failed, 9, 0, 10, null, D2.AddHours(5)),

            // ratings (all on D0)
            Rate("alice", A, null, ChatRating.Up, D0.AddHours(10).AddMinutes(5)),
            Rate("bob", A, null, ChatRating.Up, D0.AddHours(10).AddMinutes(6)),
            Rate("carol", A, null, ChatRating.Down, D0.AddHours(10).AddMinutes(7)),
            Rate("carol", A, ChatRating.Down, ChatRating.Up, D0.AddHours(10).AddMinutes(8)),
            Rate("alice", A, null, ChatRating.Down, D0.AddHours(11).AddMinutes(5)),
            Rate("bob", B, null, ChatRating.Down, D0.AddHours(10).AddMinutes(9)),
            Rate("carol", B, null, ChatRating.Up, D0.AddHours(10).AddMinutes(10)),
            Rate("carol", B, ChatRating.Up, null, D0.AddHours(10).AddMinutes(11)),
        };
        return e;
    }

    public const int EventCount = 24;
}
