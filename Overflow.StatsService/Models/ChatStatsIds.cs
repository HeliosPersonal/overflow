using System.Globalization;

namespace Overflow.StatsService.Models;

/// <summary>Deterministic document ids and day bucketing for chat statistics.</summary>
public static class ChatStatsIds
{
    public const string UnknownModel = "unknown";

    public static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>UTC calendar day of an event timestamp (event DateTimes are UTC; Kind may be Unspecified after serialisation).</summary>
    public static DateOnly DayOf(DateTime utc) => DateOnly.FromDateTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    public static string ModelKey(string? modelId) => string.IsNullOrWhiteSpace(modelId) ? UnknownModel : modelId;

    public static string UserDaily(string userId, DateOnly date) => $"{userId}:{Day(date)}";

    public static string ModelDaily(string modelId, DateOnly date) => $"{ModelKey(modelId)}:{Day(date)}";

    public static string ActiveUser(string userId, DateOnly date) => $"{Day(date)}:{userId}";

    public static string GlobalDaily(DateOnly date) => Day(date);
}
