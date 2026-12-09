using NpgsqlTypes;
using Overflow.Contracts;

namespace Overflow.ChatService.Models;

public class Message
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TopicId { get; set; }
    public MessageRole Role { get; set; }
    public required string Content { get; set; }
    public string? ModelId { get; set; }
    public ChatMessageStatus Status { get; set; } = ChatMessageStatus.Completed;
    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }
    public bool TokensEstimated { get; set; }
    public int? LatencyMs { get; set; }
    public int? TtftMs { get; set; }
    public ChatRating? Rating { get; set; }
    /// <summary>For assistant messages: the user message this answers. Regenerations share it.</summary>
    public Guid? ParentMessageId { get; set; }
    /// <summary>Web sources used for this reply, in citation order (jsonb). Null when no search was performed.</summary>
    public List<MessageSource>? Sources { get; set; }
    /// <summary>Queries the model sent to web_search (text[]). Null when no search was performed.</summary>
    public List<string>? SearchQueries { get; set; }
    public DateTime CreatedAt { get; set; }
    public NpgsqlTsVector SearchVector { get; set; } = null!;
}
