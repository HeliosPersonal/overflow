using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Messages.Generation;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Llm.Search;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Features.Messages.Commands;

public record RegenerateMessageCommand(string UserId, Guid TopicId, Guid UserMessageId, string? ModelId, bool WebSearch = false, bool IsAdmin = false)
    : ICommand<Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>>;

public class RegenerateMessageHandler(
    ChatDbContext db,
    IModelRegistry models,
    IRateLimiter rateLimiter,
    IGenerationLock generationLock,
    GenerationRunner runner,
    IOptions<ChatServiceOptions> options,
    ISearchSessionFactory searchSessions) : IRequestHandler<RegenerateMessageCommand, Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>>
{
    public async Task<Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>> Handle(
        RegenerateMessageCommand request, CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var topic = await db.Topics.FirstOrDefaultAsync(
            t => t.Id == request.TopicId && t.UserId == request.UserId, cancellationToken);
        if (topic is null)
        {
            return DomainErrors.TopicNotFound;
        }

        var modelId = ModelResolution.Resolve(models, request.ModelId, topic.DefaultModelId, request.IsAdmin);
        var model = models.FindFor(modelId, request.IsAdmin);
        if (model is null)
        {
            return DomainErrors.UnknownModel;
        }

        if (request.WebSearch && !model.SupportsTools)
        {
            return DomainErrors.ToolsNotSupported;
        }

        // Lock first so a rejected concurrent request (409) does not burn rate-limit quota, and so the
        // history / latest-turn check below cannot go stale while another generation is writing.
        var lease = await generationLock.TryAcquireAsync(request.UserId, cancellationToken);
        if (lease is null)
        {
            return DomainErrors.GenerationInProgress;
        }

        try
        {
            var history = await db.Messages.AsNoTracking()
                .Where(m => m.TopicId == topic.Id)
                .OrderBy(m => m.CreatedAt)
                .ToListAsync(cancellationToken);

            var target = history.FirstOrDefault(m => m.Id == request.UserMessageId && m.Role == MessageRole.User);
            if (target is null)
            {
                await lease.DisposeAsync();
                return DomainErrors.MessageNotFound;
            }

            if (history.Any(m => m.Role == MessageRole.User && m.CreatedAt > target.CreatedAt))
            {
                await lease.DisposeAsync();
                return DomainErrors.NotLatestTurn;
            }

            var quota = await rateLimiter.TryAcquireAsync(request.UserId, cancellationToken);
            if (!quota.Allowed)
            {
                await lease.DisposeAsync();
                return DomainErrors.RateLimited(quota.RetryAfter);
            }

            if (topic.DefaultModelId != modelId)
            {
                topic.DefaultModelId = modelId;
                await db.SaveChangesAsync(cancellationToken);
            }

            // Context = everything up to and including the target turn, without its existing replies.
            var upToTarget = history
                .Where(m => m.CreatedAt <= target.CreatedAt && m.ParentMessageId != target.Id)
                .ToList();
            var systemPrompt = request.WebSearch ? $"{opts.SystemPrompt}\n\n{WebSearchPrompt.Suffix}" : opts.SystemPrompt;
            var context = ContextBuilder.Build(upToTarget, systemPrompt, model.ContextWindow, opts.ReserveTokens);

            // First exchange = the topic has no assistant reply yet (e.g. the first attempt failed).
            var generation = new GenerationRequest(
                topic.Id, request.UserId, modelId, target.Id,
                IsRegenerate: true,
                IsFirstExchange: history.All(m => m.Role != MessageRole.Assistant),
                Context: context,
                Search: request.WebSearch ? searchSessions.Create(request.UserId) : null);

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
