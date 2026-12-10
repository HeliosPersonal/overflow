using Overflow.StatsService.Features.Chat;
using Overflow.StatsService.Models;

namespace Overflow.StatsService.Tests.Unit;

public class TimeZoneStatsTests
{
    private static readonly TimeZoneInfo Kyiv = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");
    private static readonly TimeZoneInfo Kolkata = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    [Fact]
    public void SlotOf_FloorsToQuarterHour()
    {
        Assert.Equal((new DateOnly(2026, 12, 9), 95), ChatStatsIds.SlotOf(new DateTime(2026, 12, 9, 23, 59, 59, DateTimeKind.Utc)));
        Assert.Equal((new DateOnly(2026, 12, 10), 0), ChatStatsIds.SlotOf(new DateTime(2026, 12, 10, 0, 14, 59, DateTimeKind.Utc)));
        Assert.Equal((new DateOnly(2026, 12, 10), 1), ChatStatsIds.SlotOf(new DateTime(2026, 12, 10, 0, 15, 0, DateTimeKind.Unspecified)));
    }

    [Fact]
    public void LocalDateOf_ReproducesTheMidnightBug_KyivIsAlreadyTheNextDay()
    {
        // 22:24 UTC on 9 Dec is 00:24 on 10 Dec in Kyiv (UTC+2).
        var (date, slot) = ChatStatsIds.SlotOf(new DateTime(2026, 12, 9, 22, 24, 0, DateTimeKind.Utc));

        Assert.Equal(new DateOnly(2026, 12, 9), ChatStatsIds.LocalDateOf(date, slot, TimeZoneInfo.Utc));
        Assert.Equal(new DateOnly(2026, 12, 10), ChatStatsIds.LocalDateOf(date, slot, Kyiv));
    }

    [Fact]
    public void LocalDateOf_HandlesHalfHourZones_AndZonesBehindUtc()
    {
        // 18:30 UTC is exactly local midnight in Kolkata (UTC+5:30); 18:15 is not.
        var (d1, s1) = ChatStatsIds.SlotOf(new DateTime(2026, 12, 9, 18, 30, 0, DateTimeKind.Utc));
        var (d2, s2) = ChatStatsIds.SlotOf(new DateTime(2026, 12, 9, 18, 15, 0, DateTimeKind.Utc));
        Assert.Equal(new DateOnly(2026, 12, 10), ChatStatsIds.LocalDateOf(d1, s1, Kolkata));
        Assert.Equal(new DateOnly(2026, 12, 9), ChatStatsIds.LocalDateOf(d2, s2, Kolkata));

        // 03:00 UTC on 10 Dec is still the evening of 9 Dec in New York (UTC-5).
        var (d3, s3) = ChatStatsIds.SlotOf(new DateTime(2026, 12, 10, 3, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateOnly(2026, 12, 9), ChatStatsIds.LocalDateOf(d3, s3, NewYork));
    }

    [Fact]
    public void LocalDateOf_FollowsDaylightSaving()
    {
        // Kyiv is UTC+3 in summer: 21:30 UTC is already the next day.
        var (date, slot) = ChatStatsIds.SlotOf(new DateTime(2026, 7, 1, 21, 30, 0, DateTimeKind.Utc));
        Assert.Equal(new DateOnly(2026, 7, 2), ChatStatsIds.LocalDateOf(date, slot, Kyiv));
    }

    [Fact]
    public void LocalWindow_UsesTheZonesToday()
    {
        var now = new DateTimeOffset(2026, 12, 9, 22, 24, 0, TimeSpan.Zero);

        var utc = LocalWindow.Create(now, null, 7);
        var kyiv = LocalWindow.Create(now, Kyiv, 7);

        Assert.Equal(new DateOnly(2026, 12, 9), utc.End);
        Assert.Equal(new DateOnly(2026, 12, 10), kyiv.End);
        Assert.Equal(new DateOnly(2026, 12, 4), kyiv.Start);
        Assert.Equal(new DateOnly(2026, 12, 3), kyiv.FetchFrom);
        Assert.Equal(new DateOnly(2026, 12, 11), kyiv.FetchTo);
    }

    [Fact]
    public void Within_TrimsByLocalDate()
    {
        var window = LocalWindow.Create(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero), Kyiv, 1);
        var inside = Global(new DateOnly(2026, 12, 9), 22);   // 00:xx on 10 Dec in Kyiv
        var outside = Global(new DateOnly(2026, 12, 9), 20);  // 22:xx on 9 Dec in Kyiv

        Assert.Equal([inside], window.Within([inside, outside]));
    }

    [Fact]
    public void SummarizeUser_GroupsSlotsIntoLocalDays()
    {
        var docs = new[]
        {
            User(new DateOnly(2026, 12, 9), 20, 2),  // 20:xx UTC -> 22:xx 9 Dec Kyiv
            User(new DateOnly(2026, 12, 9), 22, 3),  // 22:xx UTC -> 00:xx 10 Dec Kyiv
            User(new DateOnly(2026, 12, 10), 5, 4),  // 10 Dec Kyiv
        };

        var utc = ChatStatsAggregator.SummarizeUser(docs, 30);
        var kyiv = ChatStatsAggregator.SummarizeUser(docs, 30, Kyiv);

        Assert.Equal([new DailyCount(new DateOnly(2026, 12, 9), 5), new DailyCount(new DateOnly(2026, 12, 10), 4)], utc.Daily);
        Assert.Equal([new DailyCount(new DateOnly(2026, 12, 9), 2), new DailyCount(new DateOnly(2026, 12, 10), 7)], kyiv.Daily);
        Assert.Equal(2, kyiv.Totals.ActiveDays);
        Assert.Equal(9, kyiv.Totals.Messages);
    }

    [Fact]
    public void SummarizeOverview_CountsDauPerLocalDay_AndDistinctUsersAcrossSlots()
    {
        var d = new DateOnly(2026, 12, 9);
        var active = new[]
        {
            Dau("u1", d, 82),   // 20:30 UTC -> 9 Dec Kyiv
            Dau("u1", d, 90),   // 22:30 UTC -> 10 Dec Kyiv
            Dau("u2", d, 90),   // 10 Dec Kyiv
            Dau("u2", d, 92),   // 10 Dec Kyiv, same user again
        };

        var r = ChatStatsAggregator.SummarizeOverview([], active, [], d, d.AddDays(1), Kyiv);

        Assert.Equal(1, r.Daily[0].ActiveUsers);
        Assert.Equal(2, r.Daily[1].ActiveUsers);
    }

    private static GlobalDailyStats Global(DateOnly date, int hour) =>
        new() { Id = $"{date}:{hour}", Date = date, Slot = hour * 4, Messages = 1 };

    private static UserDailyChatStats User(DateOnly date, int hour, int messages) =>
        new() { Id = $"u:{date}:{hour}", UserId = "u", Date = date, Slot = hour * 4, Messages = messages };

    private static DailyActiveUser Dau(string user, DateOnly date, int slot) =>
        new() { Id = $"{date}:{slot}:{user}", UserId = user, Date = date, Slot = slot };
}
