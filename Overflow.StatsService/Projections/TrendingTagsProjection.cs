using JasperFx.Events;
using Marten;
using Marten.Events.Projections;
using Overflow.Contracts;
using Overflow.StatsService.Models;

namespace Overflow.StatsService.Projections;

public partial class TrendingTagsProjection : EventProjection
{
    // Marten discovers Project(TEvent, IDocumentOperations, CancellationToken) by convention.
    public async Task Project(IEvent<QuestionCreated> ev, IDocumentOperations ops, 
        CancellationToken ct)
    {
        var day = DateOnly.FromDateTime(DateTime.SpecifyKind(ev.Data.Created, DateTimeKind.Utc));
        foreach (var tag in ev.Data.Tags)
        {
            var id = $"{tag}:{day:yyyy-MM-dd}";
            var doc = await ops.LoadAsync<TagDailyUsage>(id, ct)
                ?? new TagDailyUsage{Id = id, Tag = tag, Date = day, Count = 0};
            
            doc.Count += 1;
            ops.Store(doc);
        }
    }
}