using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Infrastructure;
using Overflow.Contracts;

namespace Overflow.ChatService.Features.Topics.Commands;

public record DeleteTopicCommand(string UserId, Guid TopicId) : ICommand<UnitResult<ChatError>>;

public class DeleteTopicHandler(ChatDbContext db, ITransactionalPublisher publisher, TimeProvider time)
    : IRequestHandler<DeleteTopicCommand, UnitResult<ChatError>>
{
    public async Task<UnitResult<ChatError>> Handle(DeleteTopicCommand request, CancellationToken cancellationToken)
    {
        var topic = await db.Topics.FirstOrDefaultAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (topic is null)
        {
            return DomainErrors.TopicNotFound;
        }

        db.Topics.Remove(topic); // messages cascade in the database
        await publisher.SaveAndPublishAsync(db,
            [new ChatTopicDeleted(topic.Id, topic.UserId, time.GetUtcNow().UtcDateTime)], cancellationToken);

        return UnitResult.Success<ChatError>();
    }
}
