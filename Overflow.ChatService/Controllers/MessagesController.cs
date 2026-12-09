using CommandFlow;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Features.Messages.Commands;
using Overflow.ChatService.Features.Messages.Queries;
using Overflow.ChatService.Http;
using Overflow.Common.CommonExtensions;

namespace Overflow.ChatService.Controllers;

[ApiController]
[Route("chats")]
[Authorize(Policy = ChatPolicies.FullAccount)]
public class MessagesController(ISender sender) : ControllerBase
{
    private const long MaxBodyBytes = 64 * 1024;

    [HttpGet("topics/{topicId:guid}/messages")]
    public async Task<IResult> History(Guid topicId, CancellationToken ct)
    {
        var result = await sender.Send(new GetMessagesQuery(User.GetRequiredUserId(), topicId), ct);
        return result.IsSuccess ? Results.Ok(result.Value) : result.Error.ToHttpResult(Response);
    }

    /// <summary>SSE stream: start → (tool_start → tool_end)* → delta* → done | error.</summary>
    [HttpPost("topics/{topicId:guid}/messages")]
    [RequestSizeLimit(MaxBodyBytes)]
    public async Task<IResult> Send(Guid topicId, SendMessageDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new SendMessageCommand(User.GetRequiredUserId(), topicId, dto.Content, dto.ModelId, dto.WebSearch, User.IsInRole("admin")), ct);
        return result.IsSuccess ? SseResults.Stream(Response, result.Value) : result.Error.ToHttpResult(Response);
    }

    /// <summary>SSE stream for a new variant of the latest answer.</summary>
    [HttpPost("topics/{topicId:guid}/messages/{messageId:guid}/regenerate")]
    [RequestSizeLimit(MaxBodyBytes)]
    public async Task<IResult> Regenerate(Guid topicId, Guid messageId, RegenerateDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new RegenerateMessageCommand(User.GetRequiredUserId(), topicId, messageId, dto.ModelId, dto.WebSearch, User.IsInRole("admin")), ct);
        return result.IsSuccess ? SseResults.Stream(Response, result.Value) : result.Error.ToHttpResult(Response);
    }

    [HttpPut("messages/{messageId:guid}/rating")]
    public async Task<IResult> Rate(Guid messageId, RateMessageDto dto, CancellationToken ct)
    {
        var result = await sender.Send(new RateMessageCommand(User.GetRequiredUserId(), messageId, dto.Rating), ct);
        return result.IsSuccess ? Results.NoContent() : result.Error.ToHttpResult(Response);
    }
}
