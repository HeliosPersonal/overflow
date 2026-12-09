using System.Collections.Concurrent;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OllamaSharp.Models;
using Overflow.ChatService.Llm.Catalog;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm;

public sealed class ModelRegistry : IModelRegistry, IDisposable
{
    public const int MaxToolIterations = 3;

    private readonly ModelSnapshotHolder _holder;
    private readonly HttpClient _ollamaHttp;
    private readonly ConcurrentDictionary<string, IChatClient> _clients = new();

    public ModelRegistry(ModelSnapshotHolder holder, IOptions<OllamaProviderOptions> ollama)
    {
        _holder = holder;
        // Deliberately NOT from IHttpClientFactory: AddServiceDefaults() attaches the standard
        // resilience handler (30 s total timeout) to factory clients, which would cut long streams.
        // Timeouts are enforced per generation by GenerationRunner instead.
        _ollamaHttp = new HttpClient
        {
            BaseAddress = new Uri(ollama.Value.Url),
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public string DefaultModelId => _holder.Current.DefaultModelId;

    public IReadOnlyList<ChatModelOptions> Models => _holder.Current.Models;

    public ChatModelOptions? Find(string modelId) => Models.FirstOrDefault(m => m.Id == modelId);

    public ChatModelOptions? FindFor(string modelId, bool isAdmin) =>
        Find(modelId) is { } m && (isAdmin || !m.AdminOnly) ? m : null;

    public IReadOnlyList<ChatModelOptions> ModelsFor(bool isAdmin) =>
        isAdmin ? Models : [.. Models.Where(m => !m.AdminOnly)];

    public IChatClient GetClient(string modelId)
    {
        var model = Find(modelId) ?? throw new ArgumentException($"Unknown model '{modelId}'.", nameof(modelId));
        // SupportsTools is part of the key: it decides whether the function-invocation wrapper is applied.
        return _clients.GetOrAdd($"{model.Id}|{model.SupportsTools}", _ => model.Provider switch
        {
            ChatProviders.Ollama => WithTools(new OllamaApiClient(_ollamaHttp, model.Id), model),
            _ => throw new InvalidOperationException($"Unsupported provider '{model.Provider}'."),
        });
    }

    /// <summary>Tool-capable models get the function-invocation loop; it is a pass-through when no tools are supplied.</summary>
    private static IChatClient WithTools(IChatClient inner, ChatModelOptions model) =>
        !model.SupportsTools
            ? inner
            : new ChatClientBuilder(inner)
                .UseFunctionInvocation(configure: c => c.MaximumIterationsPerRequest = MaxToolIterations)
                .Build();

    public ChatOptions CreateOptions(string modelId, int maxOutputTokens)
    {
        var options = new ChatOptions { ModelId = modelId, MaxOutputTokens = maxOutputTokens };
        // Reasoning models (qwen3.x) otherwise spend the whole budget "thinking" and return empty content.
        options.AddOllamaOption(OllamaOption.Think, false);
        // Ollama defaults to a small context (2-4k) regardless of the model; make the configured window real.
        if (Find(modelId) is { } model)
        {
            options.AddOllamaOption(OllamaOption.NumCtx, model.ContextWindow);
        }
        return options;
    }

    public void Dispose() => _ollamaHttp.Dispose();
}
