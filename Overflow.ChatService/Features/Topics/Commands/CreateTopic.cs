using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.DTOs;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.Contracts;

namespace Overflow.ChatService.Features.Topics.Commands;

public record CreateTopicCommand(string UserId, string? ModelId, bool IsAdmin = false) : ICommand<Result<TopicDto, ChatError>>;

public class CreateTopicHandler(
    ChatDbContext db,
    IModelRegistry models,
    ITransactionalPublisher publisher,
    IOptions<ChatServiceOptions> options,
    TimeProvider time) : IRequestHandler<CreateTopicCommand, Result<TopicDto, ChatError>>
{
    public async Task<Result<TopicDto, ChatError>> Handle(CreateTopicCommand request, CancellationToken cancellationToken)
    {
        var modelId = request.ModelId ?? models.DefaultModelId;
        if (models.FindFor(modelId, request.IsAdmin) is null)
        {
            return DomainErrors.UnknownModel;
        }

        var count = await db.Topics.CountAsync(t => t.UserId == request.UserId, cancellationToken);
        if (count >= options.Value.MaxTopicsPerUser)
        {
            return DomainErrors.TopicLimitReached;
        }

        var now = time.GetUtcNow().UtcDateTime;
        var topic = new Topic { UserId = request.UserId, DefaultModelId = modelId, CreatedAt = now, UpdatedAt = now };
        db.Topics.Add(topic);

        await publisher.SaveAndPublishAsync(db,
            [new ChatTopicCreated(topic.Id, topic.UserId, modelId, now)], cancellationToken);

        return TopicDto.From(topic);
    }
}
