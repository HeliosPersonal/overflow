using System.Globalization;

namespace Overflow.StatsService.Models;

/// <summary>
/// Deterministic document ids and time bucketing for chat statistics. Events are bucketed into 15-minute UTC slots
/// (96 per UTC day) so a query can regroup them into calendar days of any viewer time zone, including :30/:45 offsets.
/// </summary>
public static class ChatStatsIds
{
    public const string UnknownModel = "unknown";
    public const int SlotMinutes = 15;
    public const int SlotsPerDay = 24 * 60 / SlotMinutes;

    public static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>UTC date and 15-minute slot (0..95) of an event timestamp (Kind may be Unspecified after serialisation).</summary>
    public static (DateOnly Date, int Slot) SlotOf(DateTime utc)
    {
        var t = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return (DateOnly.FromDateTime(t), (int)t.TimeOfDay.TotalMinutes / SlotMinutes);
    }

    /// <summary>UTC instant at which a slot starts.</summary>
    public static DateTime InstantOf(DateOnly date, int slot) =>
        date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddMinutes(slot * SlotMinutes);

    /// <summary>Calendar date, in <paramref name="zone"/>, on which a slot starts.</summary>
    public static DateOnly LocalDateOf(DateOnly date, int slot, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(InstantOf(date, slot), zone));

    public static string ModelKey(string? modelId) => string.IsNullOrWhiteSpace(modelId) ? UnknownModel : modelId;

    private static string SlotKey(DateOnly date, int slot) => $"{Day(date)}:{slot:D2}";

    public static string UserDaily(string userId, DateOnly date, int slot = 0) => $"{userId}:{SlotKey(date, slot)}";

    public static string ModelDaily(string modelId, DateOnly date, int slot = 0) => $"{ModelKey(modelId)}:{SlotKey(date, slot)}";

    public static string ActiveUser(string userId, DateOnly date, int slot = 0) => $"{SlotKey(date, slot)}:{userId}";

    public static string GlobalDaily(DateOnly date, int slot = 0) => SlotKey(date, slot);
}
