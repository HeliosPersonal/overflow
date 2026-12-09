using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.DTOs;

namespace Overflow.ChatService.Features.Topics.Queries;

public record GetTopicQuery(string UserId, Guid TopicId) : IQuery<Result<TopicDto, ChatError>>;

public class GetTopicHandler(ChatDbContext db) : IRequestHandler<GetTopicQuery, Result<TopicDto, ChatError>>
{
    public async Task<Result<TopicDto, ChatError>> Handle(GetTopicQuery request, CancellationToken cancellationToken)
    {
        var topic = await db.Topics.AsNoTracking().FirstOrDefaultAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (topic is null)
        {
            return DomainErrors.TopicNotFound;
        }

        return TopicDto.From(topic);
    }
}
