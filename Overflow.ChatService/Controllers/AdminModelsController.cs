using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Features.Models.Commands;
using Overflow.ChatService.Features.Models.Queries;
using Overflow.ChatService.Http;
using Overflow.Common.CommonExtensions;

namespace Overflow.ChatService.Controllers;

/// <summary>Catalog management. The catalog is shared by staging and production, so every write affects both.</summary>
[ApiController]
[Route("chats/admin/models")]
[Authorize(Roles = "admin", Policy = ChatPolicies.FullAccount)]
public class AdminModelsController(ISender sender) : ControllerBase
{
    [HttpGet]
    public async Task<IResult> List(CancellationToken ct) =>
        Results.Ok(await sender.Send(new ListAdminModelsQuery(), ct));

    [HttpPost]
    public async Task<IResult> Create(CreateModelDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new CreateModelCommand(User.GetRequiredUserId(), dto), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpPut]
    public async Task<IResult> Update(UpdateModelDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new UpdateModelCommand(User.GetRequiredUserId(), dto), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpPut("default")]
    public async Task<IResult> SetDefault(SetDefaultModelDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new SetDefaultModelCommand(User.GetRequiredUserId(), dto.Id), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    /// <summary>The id is a query parameter because model ids contain '/' and ':'.</summary>
    [HttpDelete]
    public async Task<IResult> Delete([FromQuery] string id, CancellationToken ct)
    {
        var result = await sender.Send(new DeleteModelCommand(id), ct);
        return result.IsSuccess ? Results.NoContent() : result.Error.ToHttpResult(Response);
    }
}
