using CommandFlow;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.DTOs;

namespace Overflow.ChatService.Features.Topics.Queries;

public record ListTopicsQuery(string UserId, string? Cursor, string? Query, int PageSize = ListTopicsQuery.DefaultPageSize)
    : IQuery<TopicListDto>
{
    public const int DefaultPageSize = 30;
    public const int MaxPageSize = 50;
}

public class ListTopicsHandler(ChatDbContext db) : IRequestHandler<ListTopicsQuery, TopicListDto>
{
    public async Task<TopicListDto> Handle(ListTopicsQuery request, CancellationToken cancellationToken)
    {
        var pageSize = Math.Clamp(request.PageSize, 1, ListTopicsQuery.MaxPageSize);
        var mine = db.Topics.AsNoTracking().Where(t => t.UserId == request.UserId);

        if (!string.IsNullOrWhiteSpace(request.Query))
        {
            var q = request.Query.Trim();
            var found = await mine
                .Where(t => t.SearchVector.Matches(EF.Functions.WebSearchToTsQuery(ChatDbContext.SearchConfig, q))
                            || db.Messages.Any(m => m.TopicId == t.Id
                                && m.SearchVector.Matches(EF.Functions.WebSearchToTsQuery(ChatDbContext.SearchConfig, q))))
                .OrderByDescending(t => t.UpdatedAt)
                .Take(ListTopicsQuery.MaxPageSize)
                .Select(t => new TopicDto(t.Id, t.Title, t.IsPinned, t.DefaultModelId, t.UpdatedAt))
                .ToListAsync(cancellationToken);
            return new TopicListDto([], found, null);
        }

        var cursor = TopicCursor.Decode(request.Cursor);

        var pinned = cursor is null
            ? await mine.Where(t => t.IsPinned)
                .OrderByDescending(t => t.PinnedAt)
                .Take(ListTopicsQuery.MaxPageSize)
                .Select(t => new TopicDto(t.Id, t.Title, t.IsPinned, t.DefaultModelId, t.UpdatedAt))
                .ToListAsync(cancellationToken)
            : [];

        var unpinned = mine.Where(t => !t.IsPinned);
        if (cursor is { } before)
        {
            var (beforeAt, beforeId) = (before.UpdatedAt, before.Id);
            unpinned = unpinned.Where(t => t.UpdatedAt < beforeAt
                                           || (t.UpdatedAt == beforeAt && t.Id.CompareTo(beforeId) < 0));
        }

        var page = await unpinned
            .OrderByDescending(t => t.UpdatedAt)
            .ThenByDescending(t => t.Id)
            .Take(pageSize + 1)
            .Select(t => new TopicDto(t.Id, t.Title, t.IsPinned, t.DefaultModelId, t.UpdatedAt))
            .ToListAsync(cancellationToken);

        var hasMore = page.Count > pageSize;
        var items = hasMore ? page[..pageSize] : page;
        var next = hasMore ? TopicCursor.Encode(items[^1].UpdatedAt, items[^1].Id) : null;

        return new TopicListDto(pinned, items, next);
    }
}
