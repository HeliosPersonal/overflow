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
        services.AddHttpClient<IPageReader, HttpPageReader>(http =>
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; OverflowChatBot/1.0)");
                http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en,uk;q=0.8,ru;q=0.6");
                http.DefaultRequestHeaders.Accept.ParseAdd("text/html,text/plain;q=0.9,*/*;q=0.1");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 3,
                AutomaticDecompression = System.Net.DecompressionMethods.All,
                ConnectCallback = PublicOnlyConnect.ConnectAsync,
            });
        services.AddSingleton<ISearchQuota, RedisSearchQuota>();
        services.AddScoped<ISearchSessionFactory, SearchSessionFactory>();
        return services;
    }
}
