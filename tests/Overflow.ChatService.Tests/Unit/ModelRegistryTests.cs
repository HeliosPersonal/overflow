using Microsoft.Extensions.AI;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Options;
using OllamaSharp.Models;

namespace Overflow.ChatService.Tests.Unit;

public class ModelRegistryTests
{
    private static ChatModelsOptions Options() => new()
    {
        Default = "qwen3.5:4b",
        Models =
        [
            new ChatModelOptions { Id = "qwen3.5:4b", Provider = "ollama", DisplayName = "Qwen", ContextWindow = 32768 },
            new ChatModelOptions { Id = "llama3.2:3b", Provider = "ollama", DisplayName = "Llama", ContextWindow = 8192 },
            new ChatModelOptions { Id = "qwen3:8b", Provider = "ollama", DisplayName = "Qwen 8B", ContextWindow = 32768, SupportsTools = true },
            new ChatModelOptions { Id = "beta:1b", Provider = "ollama", DisplayName = "Beta", ContextWindow = 8192, AdminOnly = true },
        ],
    };

    private static ModelRegistry Create(ModelSnapshotHolder? holder = null) => new(
        holder ?? new ModelSnapshotHolder(ModelSnapshot.FromOptions(Options())),
        Microsoft.Extensions.Options.Options.Create(new OllamaProviderOptions { Url = "http://localhost:11434" }));

    [Fact]
    public void Find_ReturnsConfiguredModel_OrNull()
    {
        using var registry = Create();
        Assert.Equal(8192, registry.Find("llama3.2:3b")!.ContextWindow);
        Assert.Null(registry.Find("gpt-x"));
    }

    [Fact]
    public void GetClient_IsCachedPerModel()
    {
        using var registry = Create();
        Assert.Same(registry.GetClient("qwen3.5:4b"), registry.GetClient("qwen3.5:4b"));
    }

    [Fact]
    public void GetClient_ThrowsForUnknownModel()
    {
        using var registry = Create();
        Assert.Throws<ArgumentException>(() => registry.GetClient("gpt-x"));
    }

    [Fact]
    public void CreateOptions_SetsModel_MaxTokens_AndDisablesThinking()
    {
        using var registry = Create();
        var options = registry.CreateOptions("qwen3.5:4b", 512);

        Assert.Equal("qwen3.5:4b", options.ModelId);
        Assert.Equal(512, options.MaxOutputTokens);
        Assert.NotNull(options.AdditionalProperties);
        Assert.Equal(false, options.AdditionalProperties![OllamaOption.Think.Name]);
    }

    [Fact]
    public void Validator_RejectsDefaultNotInList()
    {
        var result = new ChatModelsOptionsValidator().Validate(null, new ChatModelsOptions
        {
            Default = "missing",
            Models = [new ChatModelOptions { Id = "a", Provider = "ollama", DisplayName = "A", ContextWindow = 1000 }],
        });
        Assert.True(result.Failed);
    }

    [Fact]
    public void Validator_RejectsUnsupportedProvider()
    {
        var result = new ChatModelsOptionsValidator().Validate(null, new ChatModelsOptions
        {
            Default = "a",
            Models = [new ChatModelOptions { Id = "a", Provider = "openai", DisplayName = "A", ContextWindow = 1000 }],
        });
        Assert.True(result.Failed);
    }

    [Fact]
    public void CreateOptions_SetsNumCtxFromModelContextWindow()
    {
        using var registry = Create();

        Assert.Equal(32768, registry.CreateOptions("qwen3.5:4b", 512).AdditionalProperties![OllamaOption.NumCtx.Name]);
        Assert.Equal(8192, registry.CreateOptions("llama3.2:3b", 512).AdditionalProperties![OllamaOption.NumCtx.Name]);
    }

    [Fact]
    public void BudgetValidator_RejectsReserveNotSmallerThanContextWindow()
    {
        var models = new ChatModelsOptions
        {
            Default = "a",
            Models = [new ChatModelOptions { Id = "a", Provider = "ollama", DisplayName = "A", ContextWindow = 1000 }],
        };
        ChatContextBudgetValidator For(int reserve) => new(
            Microsoft.Extensions.Options.Options.Create(new ChatServiceOptions { ReserveTokens = reserve }));

        Assert.True(For(1000).Validate(null, models).Failed);
        Assert.True(For(999).Validate(null, models).Succeeded);
    }

    [Fact]
    public void GetClient_ForToolModel_WrapsWithFunctionInvocation()
    {
        using var registry = Create();

        var client = registry.GetClient("qwen3:8b");

        var fic = client.GetService<FunctionInvokingChatClient>();
        Assert.NotNull(fic);
        Assert.Equal(ModelRegistry.MaxToolIterations, fic.MaximumIterationsPerRequest);
    }

    [Fact]
    public void GetClient_ForNonToolModel_IsNotWrapped()
    {
        using var registry = Create();

        Assert.Null(registry.GetClient("qwen3.5:4b").GetService<FunctionInvokingChatClient>());
    }

    [Fact]
    public void FindFor_HidesAdminOnlyModelsFromNonAdmins()
    {
        using var registry = Create();

        Assert.Null(registry.FindFor("beta:1b", isAdmin: false));
        Assert.NotNull(registry.FindFor("beta:1b", isAdmin: true));
        Assert.NotNull(registry.FindFor("llama3.2:3b", isAdmin: false));
        Assert.Null(registry.FindFor("missing", isAdmin: true));
    }

    [Fact]
    public void ModelsFor_FiltersByRole()
    {
        using var registry = Create();

        Assert.DoesNotContain(registry.ModelsFor(false), m => m.Id == "beta:1b");
        Assert.Contains(registry.ModelsFor(true), m => m.Id == "beta:1b");
    }

    [Fact]
    public void Registry_FollowsTheHolder_WhenTheSnapshotChanges()
    {
        var holder = new ModelSnapshotHolder(ModelSnapshot.FromOptions(Options()));
        using var registry = Create(holder);
        Assert.Equal("qwen3.5:4b", registry.DefaultModelId);

        holder.Set(new ModelSnapshot([new ChatModelOptions { Id = "x", Provider = "ollama", DisplayName = "X", ContextWindow = 8192 }], "x"));

        Assert.Equal("x", registry.DefaultModelId);
        Assert.Null(registry.Find("llama3.2:3b"));
    }

    [Fact]
    public void GetClient_IsRebuilt_WhenSupportsToolsChanges()
    {
        var holder = new ModelSnapshotHolder(new ModelSnapshot(
            [new ChatModelOptions { Id = "m", Provider = "ollama", DisplayName = "M", ContextWindow = 8192 }], "m"));
        using var registry = Create(holder);
        Assert.Null(registry.GetClient("m").GetService<Microsoft.Extensions.AI.FunctionInvokingChatClient>());

        holder.Set(new ModelSnapshot(
            [new ChatModelOptions { Id = "m", Provider = "ollama", DisplayName = "M", ContextWindow = 8192, SupportsTools = true }], "m"));

        Assert.NotNull(registry.GetClient("m").GetService<Microsoft.Extensions.AI.FunctionInvokingChatClient>());
    }
}
