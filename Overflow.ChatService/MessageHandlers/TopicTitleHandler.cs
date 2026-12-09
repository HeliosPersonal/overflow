using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Models;
using Overflow.Contracts;

namespace Overflow.ChatService.MessageHandlers;

/// <summary>Names a topic from its first completed exchange, unless the user already renamed it.</summary>
public class TopicTitleHandler(ChatDbContext db, IModelRegistry models, ILogger<TopicTitleHandler> logger)
{
    private const int TitleMaxOutputTokens = 32;

    public async Task Handle(ChatMessageCompleted message, CancellationToken ct)
    {
        if (!message.IsFirstExchange || message.Status != ChatMessageStatus.Completed)
        {
            return;
        }

        var topic = await db.Topics.FirstOrDefaultAsync(t => t.Id == message.TopicId, ct);
        if (topic is null || topic.TitleSource != TitleSource.Default)
        {
            return;
        }

        // Earliest user message and earliest reply (a failed first attempt may leave consecutive user messages).
        var user = await db.Messages.AsNoTracking()
            .Where(m => m.TopicId == topic.Id && m.Role == MessageRole.User)
            .OrderBy(m => m.CreatedAt).Select(m => m.Content).FirstOrDefaultAsync(ct);
        var assistant = await db.Messages.AsNoTracking()
            .Where(m => m.TopicId == topic.Id && m.Role == MessageRole.Assistant)
            .OrderBy(m => m.CreatedAt).Select(m => m.Content).FirstOrDefaultAsync(ct);
        if (user is null || assistant is null)
        {
            return;
        }

        try
        {
            var modelId = models.DefaultModelId;
            var response = await models.GetClient(modelId)
                .GetResponseAsync(TitlePrompt.Build(user, assistant), models.CreateOptions(modelId, TitleMaxOutputTokens), ct);
            var title = TitlePrompt.Clean(response.Text);
            if (title is null)
            {
                return;
            }

            // Conditional write: the model call takes seconds, during which the user may have renamed the topic.
            await db.Topics
                .Where(t => t.Id == topic.Id && t.TitleSource == TitleSource.Default)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.Title, title)
                    .SetProperty(t => t.TitleSource, TitleSource.Auto), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Auto-title failed for topic {TopicId}; keeping default title", topic.Id);
        }
    }
}
