using Microsoft.Extensions.Options;

namespace Overflow.ChatService.Options;

public static class OptionsRegistration
{
    public static IServiceCollection AddChatOptions(this IServiceCollection services)
    {
        services.AddOptions<ChatServiceOptions>().BindConfiguration(ChatServiceOptions.SectionName)
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<ChatModelsOptions>().BindConfiguration(ChatModelsOptions.SectionName)
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<IValidateOptions<ChatModelsOptions>, ChatModelsOptionsValidator>();
        services.AddSingleton<IValidateOptions<ChatModelsOptions>, ChatContextBudgetValidator>();
        services.AddOptions<OllamaProviderOptions>().BindConfiguration(OllamaProviderOptions.SectionName)
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<SearchOptions>().BindConfiguration(SearchOptions.SectionName)
            .ValidateDataAnnotations().ValidateOnStart();
        return services;
    }
}
