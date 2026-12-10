using Microsoft.Extensions.Configuration;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Tests.Unit;

/// <summary>
/// Loads the real ChatService appsettings files (layered the same way ASP.NET Core does) and checks the
/// ChatModels section. The web-search model qwen3:8b must only be configured for Development: staging and
/// production list models before they are pulled into the shared Ollama.
/// </summary>
public class ChatModelsConfigurationTests
{
    private const string DefaultModelId = "qwen3.5:4b";
    private const string ToolsModelId = "qwen3:8b";

    [Fact]
    public void Base_ConfiguresOnlyTheDefaultModel()
    {
        var models = Load("appsettings.json");

        Assert.Equal(DefaultModelId, models.Default);
        Assert.Equal([DefaultModelId], models.Models.Select(m => m.Id));
    }

    [Fact]
    public void Development_ConfiguresBothModels_WithToolsOnlyOnQwen3_8b()
    {
        var models = Load("appsettings.json", "appsettings.Development.json");

        Assert.Equal(DefaultModelId, models.Default);
        Assert.Equal([DefaultModelId, ToolsModelId], models.Models.Select(m => m.Id));

        var tools = models.Models.Single(m => m.Id == ToolsModelId);
        Assert.True(tools.SupportsTools);
        Assert.Equal("ollama", tools.Provider);
        Assert.Equal(32768, tools.ContextWindow);

        var defaultModel = models.Models.Single(m => m.Id == DefaultModelId);
        Assert.False(defaultModel.SupportsTools);
        Assert.Equal("ollama", defaultModel.Provider);
        Assert.Equal(32768, defaultModel.ContextWindow);
    }

    [Theory]
    [InlineData("appsettings.Staging.json")]
    [InlineData("appsettings.Production.json")]
    public void StagingAndProduction_DoNotListQwen3_8b(string environmentFile)
    {
        var models = Load("appsettings.json", environmentFile);

        Assert.DoesNotContain(ToolsModelId, models.Models.Select(m => m.Id));
        Assert.Equal([DefaultModelId], models.Models.Select(m => m.Id));
    }

    private static ChatModelsOptions Load(params string[] files)
    {
        var dir = FindChatServiceDirectory();
        var builder = new ConfigurationBuilder();
        foreach (var file in files)
        {
            builder.AddJsonFile(Path.Combine(dir, file), optional: false);
        }

        var section = builder.Build().GetSection(ChatModelsOptions.SectionName);
        return section.Get<ChatModelsOptions>() ?? throw new InvalidOperationException("ChatModels section missing.");
    }

    private static string FindChatServiceDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "Overflow.ChatService");
            if (File.Exists(Path.Combine(candidate, "appsettings.json")))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate Overflow.ChatService from " + AppContext.BaseDirectory);
    }
}
