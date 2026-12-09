using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;
using Overflow.Contracts;

namespace Overflow.ChatService.MessageHandlers;

public class UserDeletedHandler(ChatDbContext db, ILogger<UserDeletedHandler> logger)
{
    public async Task Handle(UserDeleted message)
    {
        var deleted = await db.Topics
            .Where(t => t.UserId == message.UserId)
            .ExecuteDeleteAsync(); // messages cascade in the database

        logger.LogInformation("UserDeleted cleanup: removed {Count} chat topic(s) for user {UserId}",
            deleted, message.UserId);
    }
}
