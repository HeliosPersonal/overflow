using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.DTOs;

namespace Overflow.ChatService.Features.Messages.Queries;

public record GetMessagesQuery(string UserId, Guid TopicId) : IQuery<Result<IReadOnlyList<MessageDto>, ChatError>>;

public class GetMessagesHandler(ChatDbContext db)
    : IRequestHandler<GetMessagesQuery, Result<IReadOnlyList<MessageDto>, ChatError>>
{
    public async Task<Result<IReadOnlyList<MessageDto>, ChatError>> Handle(
        GetMessagesQuery request, CancellationToken cancellationToken)
    {
        var owns = await db.Topics.AnyAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (!owns)
        {
            return DomainErrors.TopicNotFound;
        }

        var rows = await db.Messages.AsNoTracking()
            .Where(m => m.TopicId == request.TopicId)
            .OrderBy(m => m.CreatedAt)
            .Select(m => new
            {
                m.Id, m.Role, m.Content, m.ModelId, m.Status, m.Rating, m.ParentMessageId,
                m.PromptTokens, m.CompletionTokens, m.CreatedAt, m.Sources, m.SearchQueries,
            })
            .ToListAsync(cancellationToken);

        var messages = rows
            .Select(m => new MessageDto(m.Id, m.Role, m.Content, m.ModelId, m.Status, m.Rating,
                m.ParentMessageId, m.PromptTokens, m.CompletionTokens, m.CreatedAt,
                m.Sources?.Select(s => new MessageSourceDto(s.Title, s.Url, s.Snippet)).ToList(),
                m.SearchQueries))
            .ToList();

        return messages;
    }
}
