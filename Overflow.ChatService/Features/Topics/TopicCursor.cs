using System.Globalization;

namespace Overflow.ChatService.Features.Topics;

/// <summary>
/// Opaque keyset cursor over (Topic.UpdatedAt, Topic.Id) descending. The id breaks ties between topics that share
/// an UpdatedAt so a page boundary never skips rows. Legacy "ticks" cursors decode with an empty id.
/// </summary>
public static class TopicCursor
{
    public readonly record struct Position(DateTime UpdatedAt, Guid Id);

    public static string Encode(DateTime updatedAt, Guid id) =>
        $"{updatedAt.Ticks.ToString(CultureInfo.InvariantCulture)}_{id:N}";

    public static Position? Decode(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return null;
        }

        var parts = cursor.Split('_');
        var id = Guid.Empty;
        if (parts.Length > 2 || (parts.Length == 2 && !Guid.TryParseExact(parts[1], "N", out id)))
        {
            return null;
        }

        if (!long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks <= 0 || ticks > DateTime.MaxValue.Ticks)
        {
            return null;
        }

        return new Position(new DateTime(ticks, DateTimeKind.Utc), id);
    }
}
