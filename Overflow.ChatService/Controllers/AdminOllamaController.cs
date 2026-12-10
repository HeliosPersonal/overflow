using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Features.Models.Commands;
using Overflow.ChatService.Features.Models.Queries;
using Overflow.ChatService.Http;

namespace Overflow.ChatService.Controllers;

/// <summary>Management of the shared Ollama server (used by both environments).</summary>
[ApiController]
[Route("chats/admin/ollama")]
[Authorize(Roles = "admin", Policy = ChatPolicies.FullAccount)]
public class AdminOllamaController(ISender sender) : ControllerBase
{
    [HttpGet("models")]
    public async Task<IResult> Installed(CancellationToken ct)
    {
        var result = await sender.Send(new ListInstalledModelsQuery(), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpPost("pull")]
    public async Task<IResult> Pull(StartPullDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new StartPullCommand(dto.Name), ct);
        return result.IsSuccess ? Results.Accepted(value: result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpGet("pulls")]
    public async Task<IResult> Pulls(CancellationToken ct) =>
        Results.Ok(await sender.Send(new ListPullsQuery(), ct));

    /// <summary>The name is a query parameter because model names contain '/' and ':'.</summary>
    [HttpDelete("models")]
    public async Task<IResult> Delete([FromQuery] string name, CancellationToken ct)
    {
        var result = await sender.Send(new DeleteOllamaModelCommand(name), ct);
        return result.IsSuccess ? Results.NoContent() : result.Error.ToHttpResult(Response);
    }
}
