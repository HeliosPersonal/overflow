using NpgsqlTypes;

namespace Overflow.ChatService.Models;

public class Topic
{
    public const string DefaultTitle = "New chat";
    public const int MaxTitleLength = 120;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string UserId { get; set; }
    public string Title { get; set; } = DefaultTitle;
    public TitleSource TitleSource { get; set; } = TitleSource.Default;
    public bool IsPinned { get; set; }
    public DateTime? PinnedAt { get; set; }
    public required string DefaultModelId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public NpgsqlTsVector SearchVector { get; set; } = null!;
    public List<Message> Messages { get; set; } = [];
}
