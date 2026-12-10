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

public record SendMessageCommand(string UserId, Guid TopicId, string Content, string? ModelId, bool WebSearch = false, bool IsAdmin = false)
    : ICommand<Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>>;

public class SendMessageHandler(
    ChatDbContext db,
    IModelRegistry models,
    IRateLimiter rateLimiter,
    IGenerationLock generationLock,
    GenerationRunner runner,
    IOptions<ChatServiceOptions> options,
    TimeProvider time,
    ISearchSessionFactory searchSessions) : IRequestHandler<SendMessageCommand, Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>>
{
    public async Task<Result<IAsyncEnumerable<ChatStreamEvent>, ChatError>> Handle(
        SendMessageCommand request, CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var content = request.Content?.Trim() ?? "";
        if (content.Length == 0)
        {
            return DomainErrors.ContentRequired;
        }

        if (content.Length > opts.MaxMessageChars)
        {
            return DomainErrors.ContentTooLong;
        }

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

        // Lock first so a rejected concurrent request (409) does not burn rate-limit quota.
        var lease = await generationLock.TryAcquireAsync(request.UserId, cancellationToken);
        if (lease is null)
        {
            return DomainErrors.GenerationInProgress;
        }

        try
        {
            var quota = await rateLimiter.TryAcquireAsync(request.UserId, cancellationToken);
            if (!quota.Allowed)
            {
                await lease.DisposeAsync();
                return DomainErrors.RateLimited(quota.RetryAfter);
            }

            var history = await db.Messages.AsNoTracking()
                .Where(m => m.TopicId == topic.Id)
                .OrderBy(m => m.CreatedAt)
                .ToListAsync(cancellationToken);

            var now = time.GetUtcNow().UtcDateTime;
            var userMessage = new Message { TopicId = topic.Id, Role = MessageRole.User, Content = content, CreatedAt = now };
            db.Messages.Add(userMessage);
            topic.UpdatedAt = now;
            topic.DefaultModelId = modelId;
            await db.SaveChangesAsync(cancellationToken); // user message survives even if the LLM fails

            var systemPrompt = request.WebSearch ? $"{opts.SystemPrompt}\n\n{WebSearchPrompt.Suffix}" : opts.SystemPrompt;
            var context = ContextBuilder.Build([.. history, userMessage], systemPrompt, model.ContextWindow, opts.ReserveTokens);
            var generation = new GenerationRequest(
                topic.Id, request.UserId, modelId, userMessage.Id,
                IsRegenerate: false,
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
