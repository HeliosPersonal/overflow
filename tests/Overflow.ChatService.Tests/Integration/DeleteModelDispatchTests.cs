using CommandFlow;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Overflow.ChatService.Data;
using Overflow.ChatService.Features.Models.Commands;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Models;
using Overflow.ChatService.Options;
using Overflow.ChatService.Tests.Infrastructure;

namespace Overflow.ChatService.Tests.Integration;

/// <summary>Resolves DeleteModelCommand through CommandFlow's ISender, wired the way Program.cs wires it.</summary>
[Collection(PostgresCollection.Name)]
public class DeleteModelDispatchTests(PostgresFixture pg)
{
    private ServiceProvider BuildProvider(FakeSnapshotRefresh refresh)
    {
        var services = new ServiceCollection();
        services.AddCommandFlow(typeof(Program).Assembly);
        // No host here, so no IConfiguration to bind; plain option instances are what AdminModelHandlersTests uses.
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions()));
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new ChatModelsOptions()));
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<ModelsDbContext>(o => o.UseNpgsql(pg.ConnectionString));
        services.AddModelCatalog();
        // Program.cs registers the real refresher as a hosted service; the test swaps in a fake so no background work runs.
        services.AddSingleton<IModelSnapshotRefresh>(refresh);
        return services.BuildServiceProvider();
    }

    [DockerFact]
    public async Task DeleteModelCommand_IsDispatchedThroughSender_ForNonDefaultAndMissingModels()
    {
        var refresh = new FakeSnapshotRefresh();
        await using var provider = BuildProvider(refresh);

        await using (var seedScope = provider.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<ModelsDbContext>();
            await ModelsTestData.ResetAsync(db);
            var catalog = seedScope.ServiceProvider.GetRequiredService<ModelCatalog>();
            var first = await catalog.CreateAsync(new ModelInput("default-model", "Default", 8192, false, true, ModelVisibility.All), "admin-1", default);
            Assert.True(first.IsSuccess);
            var second = await catalog.CreateAsync(new ModelInput("extra-model", "Extra", 8192, false, true, ModelVisibility.All), "admin-1", default);
            Assert.True(second.IsSuccess);
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();

            var deleted = await sender.Send(new DeleteModelCommand("extra-model"), default);
            var missing = await sender.Send(new DeleteModelCommand("no-such-model"), default);

            Assert.True(deleted.IsSuccess);
            Assert.Equal("model_not_found", missing.Error.Code);
        }

        Assert.Equal(1, refresh.Calls);

        await using var verifyDb = pg.CreateModelsDbContext();
        Assert.Equal(["default-model"], await verifyDb.Catalog.Select(m => m.Id).ToListAsync());
    }
}
