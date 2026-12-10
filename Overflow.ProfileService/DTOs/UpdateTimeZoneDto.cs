namespace Overflow.ProfileService.DTOs;

/// <summary>IANA zone id, or null/blank for "automatic" (follow the browser).</summary>
public record UpdateTimeZoneDto(string? TimeZone);
