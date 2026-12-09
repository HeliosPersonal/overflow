using Microsoft.EntityFrameworkCore;
using Overflow.ChatService.Data;

namespace Overflow.ChatService.Tests.Infrastructure;

public static class ModelsTestData
{
    /// <summary>The shared-catalog tables are shared by all tests of the collection; start each test from empty tables.</summary>
    public static async Task ResetAsync(ModelsDbContext db)
    {
        await db.Catalog.ExecuteDeleteAsync();
        await db.Pulls.ExecuteDeleteAsync();
    }
}
