using Microsoft.Extensions.Options;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Search;

public static class SearchRegistration
{
    public static IServiceCollection AddWebSearch(this IServiceCollection services)
    {
        services.AddHttpClient<ISearchProvider, SearxngSearchProvider>((sp, http) =>
            http.BaseAddress = new Uri(sp.GetRequiredService<IOptions<SearchOptions>>().Value.Url.TrimEnd('/') + "/"));
        services.AddSingleton<ISearchQuota, RedisSearchQuota>();
        services.AddScoped<ISearchSessionFactory, SearchSessionFactory>();
        return services;
    }
}
