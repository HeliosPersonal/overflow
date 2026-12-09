using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Models;
using Overflow.Contracts;

namespace Overflow.ChatService.Features.Messages.Commands;

public record RateMessageCommand(string UserId, Guid MessageId, ChatRating? Rating) : ICommand<UnitResult<ChatError>>;

public class RateMessageHandler(ChatDbContext db, ITransactionalPublisher publisher, TimeProvider time)
    : IRequestHandler<RateMessageCommand, UnitResult<ChatError>>
{
    public async Task<UnitResult<ChatError>> Handle(RateMessageCommand request, CancellationToken cancellationToken)
    {
        var message = await db.Messages
            .Where(m => m.Id == request.MessageId
                        && db.Topics.Any(t => t.Id == m.TopicId && t.UserId == request.UserId))
            .FirstOrDefaultAsync(cancellationToken);
        if (message is null)
        {
            return DomainErrors.MessageNotFound;
        }

        if (message.Role != MessageRole.Assistant)
        {
            return DomainErrors.NotAssistantMessage;
        }

        if (message.Rating == request.Rating)
        {
            return UnitResult.Success<ChatError>();
        }

        var previous = message.Rating;
        message.Rating = request.Rating;

        await publisher.SaveAndPublishAsync(db,
            [new ChatMessageRated(message.Id, request.UserId, message.ModelId ?? "", previous, request.Rating,
                time.GetUtcNow().UtcDateTime)],
            cancellationToken);

        return UnitResult.Success<ChatError>();
    }
}
