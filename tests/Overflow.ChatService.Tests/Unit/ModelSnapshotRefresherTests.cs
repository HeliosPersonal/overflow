using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Tests.Unit;

public class ModelSnapshotRefresherTests
{
    private sealed class FakeLoader(Func<Task<ModelSnapshot?>> next) : IModelSnapshotLoader
    {
        public Task<ModelSnapshot?> LoadAsync(CancellationToken ct) => next();
    }

    private static ModelSnapshot Snapshot(string id) =>
        new([new ChatModelOptions { Id = id, Provider = "ollama", DisplayName = id, ContextWindow = 8192 }], id);

    private static (ModelSnapshotRefresher Refresher, ModelSnapshotHolder Holder, FakeLogger<ModelSnapshotRefresher> Log) Create(
        Func<Task<ModelSnapshot?>> next)
    {
        var services = new ServiceCollection().AddScoped<IModelSnapshotLoader>(_ => new FakeLoader(next)).BuildServiceProvider();
        var holder = new ModelSnapshotHolder(Snapshot("initial"));
        var log = new FakeLogger<ModelSnapshotRefresher>();
        return (new ModelSnapshotRefresher(services.GetRequiredService<IServiceScopeFactory>(), holder, log), holder, log);
    }

    [Fact]
    public async Task Refresh_ReplacesTheSnapshot()
    {
        var (refresher, holder, _) = Create(() => Task.FromResult<ModelSnapshot?>(Snapshot("new")));

        await refresher.RefreshAsync(default);

        Assert.Equal("new", holder.Current.DefaultModelId);
    }

    [Fact]
    public async Task Refresh_WhenTheDatabaseFails_KeepsTheLastGoodSnapshot_AndLogsAWarning()
    {
        var (refresher, holder, log) = Create(() => Task.FromException<ModelSnapshot?>(new InvalidOperationException("db down")));

        await refresher.RefreshAsync(default);

        Assert.Equal("initial", holder.Current.DefaultModelId);
        Assert.Contains(log.Collector.GetSnapshot(), r => r.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
    }

    [Fact]
    public async Task Refresh_WhenTheCatalogHasNoDefault_KeepsTheLastGoodSnapshot()
    {
        var (refresher, holder, _) = Create(() => Task.FromResult<ModelSnapshot?>(null));

        await refresher.RefreshAsync(default);

        Assert.Equal("initial", holder.Current.DefaultModelId);
    }
}
