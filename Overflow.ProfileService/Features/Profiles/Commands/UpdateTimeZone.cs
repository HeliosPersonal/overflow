using CommandFlow;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using Overflow.Common;
using Overflow.ProfileService.Data;

namespace Overflow.ProfileService.Features.Profiles.Commands;

public record UpdateTimeZoneCommand(string UserId, string? TimeZone) : ICommand<Result>;

public class UpdateTimeZoneHandler(ProfileDbContext db) : IRequestHandler<UpdateTimeZoneCommand, Result>
{
    public async Task<Result> Handle(UpdateTimeZoneCommand request, CancellationToken cancellationToken)
    {
        var zone = string.IsNullOrWhiteSpace(request.TimeZone) ? null : request.TimeZone.Trim();
        if (!TimeZones.IsValid(zone))
        {
            return Result.Failure(DomainErrors.InvalidTimeZone);
        }

        var rows = await db.UserProfiles
            .Where(p => p.Id == request.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.TimeZone, zone), cancellationToken);

        return rows > 0 ? Result.Success() : Result.Failure(DomainErrors.ProfileNotFound);
    }
}
