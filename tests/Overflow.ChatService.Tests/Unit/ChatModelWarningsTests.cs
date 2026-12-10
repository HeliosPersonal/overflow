using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Overflow.ChatService.Data;

namespace Overflow.ChatService.Tests.Unit;

/// <summary>Building the EF model must not log warnings (EF 10636 tsvector comparer, EF 20613 synthesized JSON key).</summary>
public class ChatModelWarningsTests
{
    [Fact]
    public void BuildingModel_LogsNoWarnings()
    {
        var provider = new FakeLoggerProvider();
        using var factory = LoggerFactory.Create(b => b.AddProvider(provider).SetMinimumLevel(LogLevel.Warning));
        var options = new DbContextOptionsBuilder<ChatDbContext>()
            .UseNpgsql("Host=localhost;Database=unused")
            .UseLoggerFactory(factory)
            .Options;

        using var db = new ChatDbContext(options);
        _ = db.Model;

        var warnings = provider.Collector.GetSnapshot().Select(r => r.Message).ToList();
        Assert.True(warnings.Count == 0, string.Join(Environment.NewLine, warnings));
    }
}
