using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Features.Topics.Commands;
using Overflow.ChatService.Features.Topics.Queries;
using Overflow.ChatService.Http;
using Overflow.Common.CommonExtensions;

namespace Overflow.ChatService.Controllers;

[ApiController]
[Route("chats/topics")]
[Authorize(Policy = ChatPolicies.FullAccount)]
public class TopicsController(ISender sender) : ControllerBase
{
    private const long MaxBodyBytes = 64 * 1024;

    [HttpGet]
    public async Task<IResult> List([FromQuery] string? q, [FromQuery] string? cursor, CancellationToken ct) =>
        Results.Ok(await sender.Send(new ListTopicsQuery(User.GetRequiredUserId(), cursor, q), ct));

    [HttpGet("{topicId:guid}")]
    public async Task<IResult> Get(Guid topicId, CancellationToken ct)
    {
        var result = await sender.Send(new GetTopicQuery(User.GetRequiredUserId(), topicId), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpPost]
    [RequestSizeLimit(MaxBodyBytes)]
    public async Task<IResult> Create(CreateTopicDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new CreateTopicCommand(User.GetRequiredUserId(), dto.ModelId, User.IsInRole("admin")), ct);
        return result.IsSuccess
            ? Results.Created($"/chats/topics/{result.Value.Id}", result.Value)
            : result.Error.ToHttpResult(Response);
    }

    [HttpPatch("{topicId:guid}")]
    [RequestSizeLimit(MaxBodyBytes)]
    public async Task<IResult> Update(Guid topicId, UpdateTopicDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new UpdateTopicCommand(
            User.GetRequiredUserId(), topicId, dto.Title, dto.IsPinned, dto.DefaultModelId, User.IsInRole("admin")), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpDelete("{topicId:guid}")]
    public async Task<IResult> Delete(Guid topicId, CancellationToken ct)
    {
        var result = await sender.Send(new DeleteTopicCommand(User.GetRequiredUserId(), topicId), ct);
        return result.IsSuccess ? Results.NoContent() : result.Error.ToHttpResult(Response);
    }
}
