using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Features.Messages.Commands;

public record RegenerateMessageCommand(string UserId, Guid TopicId, Guid UserMessageId, string? ModelId)
    : ICommand<Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>>;

public class RegenerateMessageHandler(
    ChatDbContext db,
    IModelRegistry models,
    IRateLimiter rateLimiter,
    IGenerationLock generationLock,
    GenerationRunner runner,
    IOptions<ChatServiceOptions> options) : IRequestHandler<RegenerateMessageCommand, Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>>
{
    public async Task<Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>> Handle(
        RegenerateMessageCommand request, CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var topic = await db.Topics.AsNoTracking().FirstOrDefaultAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (topic is null)
        {
            return DomainErrors.TopicNotFound;
        }

        var history = await db.Messages.AsNoTracking()
            .Where(m => m.TopicId == topic.Id)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(cancellationToken);

        var target = history.FirstOrDefault(m => m.Id == request.UserMessageId && m.Role == MessageRole.User);
        if (target is null)
        {
            return DomainErrors.MessageNotFound;
        }

        if (history.Any(m => m.Role == MessageRole.User && m.CreatedAt > target.CreatedAt))
        {
            return DomainErrors.NotLatestTurn;
        }

        var modelId = request.ModelId ?? topic.DefaultModelId;
        var model = models.Find(modelId);
        if (model is null)
        {
            return DomainErrors.UnknownModel;
        }

        var quota = await rateLimiter.TryAcquireAsync(request.UserId, cancellationToken);
        if (!quota.Allowed)
        {
            return DomainErrors.RateLimited(quota.RetryAfter);
        }

        var lease = await generationLock.TryAcquireAsync(request.UserId, cancellationToken);
        if (lease is null)
        {
            return DomainErrors.GenerationInProgress;
        }

        try
        {
            // Context = everything up to and including the target turn, without its existing replies.
            var upToTarget = history
                .Where(m => m.CreatedAt <= target.CreatedAt && m.ParentMessageId != target.Id)
                .ToList();
            var context = ContextBuilder.Build(upToTarget, opts.SystemPrompt, model.ContextWindow, opts.ReserveTokens);

            var generation = new GenerationRequest(
                topic.Id, request.UserId, modelId, target.Id,
                IsRegenerate: true, IsFirstExchange: false, Context: context);

            return Result.Success<IAsyncEnumerable<ChatStreamEvent>, ChatError>(
                LeasedStream.Create(lease, once => runner.RunAsync(generation, once, cancellationToken)));
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }
}
