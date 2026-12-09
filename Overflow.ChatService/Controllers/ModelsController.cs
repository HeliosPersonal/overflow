using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.ChatService.Features.Models.Queries;

namespace Overflow.ChatService.Controllers;

[ApiController]
[Route("chats/models")]
[Authorize(Policy = ChatPolicies.FullAccount)]
public class ModelsController(ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> Get(CancellationToken ct) =>
        Results.Ok(await sender.Send(new GetModelsQuery(User.IsInRole("admin")), ct));
}
