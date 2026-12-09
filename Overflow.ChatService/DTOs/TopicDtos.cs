using Overflow.ChatService.Models;

namespace Overflow.ChatService.DTOs;

public record TopicDto(Guid Id, string Title, bool IsPinned, string DefaultModelId, DateTime UpdatedAt)
{
    public static TopicDto From(Topic t) => new(t.Id, t.Title, t.IsPinned, t.DefaultModelId, t.UpdatedAt);
}

public record TopicListDto(IReadOnlyList<TopicDto> Pinned, IReadOnlyList<TopicDto> Items, string? NextCursor);

public record CreateTopicDto(string? ModelId);

public record UpdateTopicDto(string? Title, bool? IsPinned, string? DefaultModelId);
