using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Overflow.ChatService.Data;
using Overflow.ChatService.Llm.Ollama;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Catalog;

public static class CatalogRegistration
{
    public static IServiceCollection AddModelCatalog(this IServiceCollection services)
    {
        // Until the first successful load the registry serves the seed models from appsettings.
        services.AddSingleton(sp => new ModelSnapshotHolder(
            ModelSnapshot.FromOptions(sp.GetRequiredService<IOptions<ChatModelsOptions>>().Value)));
        services.AddScoped<IModelSnapshotLoader, ModelSnapshotLoader>();
        services.AddSingleton<ModelSnapshotRefresher>();
        services.AddHostedService(sp => sp.GetRequiredService<ModelSnapshotRefresher>());
        services.AddSingleton<IModelSnapshotRefresh>(sp => sp.GetRequiredService<ModelSnapshotRefresher>());
        services.AddScoped<ModelCatalog>();
        services.AddSingleton<IOllamaAdmin, OllamaAdminClient>();
        services.AddSingleton<ModelPullService>();
        return services;
    }

    /// <summary>Fills an empty catalog from <c>ChatModelsSeed</c>. A down database must not stop the service from starting.</summary>
    public static async Task SeedModelCatalogAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("ModelCatalogSeeder");
        try
        {
            await ModelCatalogSeeder.SeedAsync(
                scope.ServiceProvider.GetRequiredService<ModelsDbContext>(),
                scope.ServiceProvider.GetRequiredService<IOptions<ChatModelsOptions>>().Value,
                scope.ServiceProvider.GetRequiredService<TimeProvider>(),
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not seed the model catalog; the seed models from appsettings stay in use");
        }
    }
}
