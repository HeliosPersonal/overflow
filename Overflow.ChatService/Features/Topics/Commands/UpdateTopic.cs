using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;

namespace Overflow.ChatService.Features.Topics.Commands;

public record UpdateTopicCommand(string UserId, Guid TopicId, string? Title, bool? IsPinned, string? DefaultModelId, bool IsAdmin = false)
    : ICommand<Result<TopicDto, ChatError>>;

public class UpdateTopicHandler(ChatDbContext db, IModelRegistry models, TimeProvider time)
    : IRequestHandler<UpdateTopicCommand, Result<TopicDto, ChatError>>
{
    public async Task<Result<TopicDto, ChatError>> Handle(UpdateTopicCommand request, CancellationToken cancellationToken)
    {
        var topic = await db.Topics.FirstOrDefaultAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (topic is null)
        {
            return DomainErrors.TopicNotFound;
        }

        if (request.Title is not null)
        {
            var title = request.Title.Trim();
            if (title.Length is 0 or > Topic.MaxTitleLength)
            {
                return DomainErrors.TitleInvalid;
            }

            topic.Title = title;
            topic.TitleSource = TitleSource.User;
        }

        if (request.IsPinned is { } pinned && pinned != topic.IsPinned)
        {
            topic.IsPinned = pinned;
            topic.PinnedAt = pinned ? time.GetUtcNow().UtcDateTime : null;
        }

        if (request.DefaultModelId is not null)
        {
            if (models.FindFor(request.DefaultModelId, request.IsAdmin) is null)
            {
                return DomainErrors.UnknownModel;
            }

            topic.DefaultModelId = request.DefaultModelId;
        }

        await db.SaveChangesAsync(cancellationToken);
        return TopicDto.From(topic);
    }
}
