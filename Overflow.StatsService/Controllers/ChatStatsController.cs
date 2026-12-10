using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.Common;
using Overflow.Common.CommonExtensions;
using Overflow.StatsService.Features.Chat;
using Overflow.StatsService.Features.Chat.Queries;

namespace Overflow.StatsService.Controllers;

/// <summary>
/// Chat statistics. <c>tz</c> is the viewer's IANA time zone: days, "today" and windows are computed in it
/// (missing = UTC, unknown = 400).
/// </summary>
[ApiController]
[Route("stats")]
public class ChatStatsController(ISender sender) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("chat/public")]
    public async Task<ActionResult<PublicChatStats>> GetPublic([FromQuery] int? days, [FromQuery] string? tz)
    {
        if (!TimeZones.IsValid(tz)) return InvalidZone();
        return Ok(await sender.Send(new GetPublicChatStatsQuery(DaysWindow.Clamp(days, 7, 30), tz)));
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<MyChatStats>> GetMe([FromQuery] int? days, [FromQuery] string? tz)
    {
        if (!TimeZones.IsValid(tz)) return InvalidZone();
        return Ok(await sender.Send(new GetMyChatStatsQuery(User.GetRequiredUserId(), DaysWindow.Clamp(days, 365, 366), tz)));
    }

    [Authorize(Roles = "admin")]
    [HttpGet("admin/overview")]
    public async Task<ActionResult<AdminOverview>> GetAdminOverview([FromQuery] int? days, [FromQuery] string? tz)
    {
        if (!TimeZones.IsValid(tz)) return InvalidZone();
        return Ok(await sender.Send(new GetAdminOverviewQuery(DaysWindow.Clamp(days, 30, 90), tz)));
    }

    [Authorize(Roles = "admin")]
    [HttpGet("admin/models")]
    public async Task<ActionResult<IReadOnlyList<ModelSummary>>> GetAdminModels([FromQuery] int? days, [FromQuery] string? tz)
    {
        if (!TimeZones.IsValid(tz)) return InvalidZone();
        return Ok(await sender.Send(new GetAdminModelsQuery(DaysWindow.Clamp(days, 30, 90), tz)));
    }

    private BadRequestObjectResult InvalidZone() => BadRequest(new { message = "Unknown time zone" });
}
