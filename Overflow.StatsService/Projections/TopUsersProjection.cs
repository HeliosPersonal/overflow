using JasperFx.Events;
using Marten;
using Marten.Events.Projections;
using Overflow.Contracts;
using Overflow.StatsService.Models;

namespace Overflow.StatsService.Projections;

public partial class TopUsersProjection : EventProjection
{
    // Marten discovers Project(TEvent, IDocumentOperations, CancellationToken) by convention.
    public async Task Project(IEvent<UserReputationChanged> ev, IDocumentOperations ops, 
        CancellationToken ct)
    {
        var day = DateOnly.FromDateTime(ev.Timestamp.UtcDateTime);
        
        var data = ev.Data;
        var id = $"{data.UserId}:{day:yyyy-MM-dd}";

        var doc = await ops.LoadAsync<UserDailyReputation>(id, ct)
                  ?? new UserDailyReputation
                  {
                      Id = id,
                      UserId = data.UserId,
                      Date = day,
                      Delta = 0
                  };
        
        doc.Delta += data.Delta;
        ops.Store(doc);
    }
}