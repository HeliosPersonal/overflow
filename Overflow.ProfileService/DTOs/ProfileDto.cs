using Overflow.ProfileService.Models;

namespace Overflow.ProfileService.DTOs;

public record ProfileDto(
    string UserId,
    string DisplayName,
    string? Email,
    string? Description,
    string? AvatarUrl,
    DateTime JoinedAt,
    ThemePreference ThemePreference,
    string? TimeZone = null);