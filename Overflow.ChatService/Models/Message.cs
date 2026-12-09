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
    public DateTime CreatedAt { get; set; }
    public NpgsqlTsVector SearchVector { get; set; } = null!;
}
