using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Models.Admin;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Llm.Ollama;

namespace Overflow.ChatService.Features.Models.Queries;

public record ListPullsQuery : IQuery<IReadOnlyList<PullDto>>;

public class ListPullsHandler(ModelsDbContext db, TimeProvider time) : IRequestHandler<ListPullsQuery, IReadOnlyList<PullDto>>
{
    public async Task<IReadOnlyList<PullDto>> Handle(ListPullsQuery request, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var since = now.AddHours(-24);
        var rows = await db.Pulls.AsNoTracking().Where(p => p.UpdatedAt > since).OrderByDescending(p => p.StartedAt).ToListAsync(cancellationToken);
        return [.. rows.Select(p => new PullDto(p.Name, ModelPullService.EffectiveStatus(p, now), p.Completed, p.Total, p.Error, p.StartedAt, p.UpdatedAt))];
    }
}
