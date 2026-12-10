namespace Overflow.Common;

/// <summary>IANA time zone helpers shared by services (user preference validation, statistics windows).</summary>
public static class TimeZones
{
    public const string Utc = "UTC";

    /// <summary>
    /// Resolves an IANA id. Null/blank means UTC. Returns false for unknown ids and for anything that is not a plain
    /// zone id (the value ends up in cache keys and query strings, so it is restricted to a safe alphabet).
    /// </summary>
    public static bool TryResolve(string? id, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Utc;
        if (string.IsNullOrWhiteSpace(id))
        {
            return true;
        }

        if (id.Length > 64 || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '_' or '-' or '+'))
        {
            return false;
        }

        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return false;
        }
    }

    public static bool IsValid(string? id) => TryResolve(id, out _);
}
