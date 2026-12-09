using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.Common.CommonExtensions;
using Overflow.StatsService.Features.Chat;
using Overflow.StatsService.Features.Chat.Queries;

namespace Overflow.StatsService.Controllers;

/// <summary>Chat statistics. Same route prefix as <see cref="StatsController"/> (Q&amp;A endpoints stay anonymous).</summary>
[ApiController]
[Route("stats")]
public class ChatStatsController(ISender sender) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("chat/public")]
    public async Task<ActionResult<PublicChatStats>> GetPublic([FromQuery] int? days)
        => Ok(await sender.Send(new GetPublicChatStatsQuery(DaysWindow.Clamp(days, 7, 30))));

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<MyChatStats>> GetMe([FromQuery] int? days)
        => Ok(await sender.Send(new GetMyChatStatsQuery(User.GetRequiredUserId(), DaysWindow.Clamp(days, 365, 366))));

    [Authorize(Roles = "admin")]
    [HttpGet("admin/overview")]
    public async Task<ActionResult<AdminOverview>> GetAdminOverview([FromQuery] int? days)
        => Ok(await sender.Send(new GetAdminOverviewQuery(DaysWindow.Clamp(days, 30, 90))));

    [Authorize(Roles = "admin")]
    [HttpGet("admin/models")]
    public async Task<ActionResult<IReadOnlyList<ModelSummary>>> GetAdminModels([FromQuery] int? days)
        => Ok(await sender.Send(new GetAdminModelsQuery(DaysWindow.Clamp(days, 30, 90))));
}
