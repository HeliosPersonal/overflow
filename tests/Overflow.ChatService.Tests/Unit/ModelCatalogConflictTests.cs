using Microsoft.EntityFrameworkCore;
using Npgsql;
using Overflow.ChatService.Llm.Catalog;

namespace Overflow.ChatService.Tests.Unit;

public class ModelCatalogConflictTests
{
    [Fact]
    public void Concurrency_exception_is_a_conflict() =>
        Assert.True(ModelCatalog.IsConflict(new DbUpdateConcurrencyException("x")));

    [Fact]
    public void Unique_violation_is_a_conflict()
    {
        var inner = new PostgresException("dup", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation);
        Assert.True(ModelCatalog.IsConflict(new DbUpdateException("x", inner)));
    }

    [Fact]
    public void Plain_update_exception_is_not_a_conflict() =>
        Assert.False(ModelCatalog.IsConflict(new DbUpdateException("x")));

    [Fact]
    public void Other_postgres_error_is_not_a_conflict()
    {
        var inner = new PostgresException("conn", "ERROR", "ERROR", PostgresErrorCodes.ConnectionFailure);
        Assert.False(ModelCatalog.IsConflict(new DbUpdateException("x", inner)));
    }
}
