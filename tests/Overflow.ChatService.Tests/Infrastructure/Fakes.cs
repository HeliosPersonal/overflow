using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Overflow.ChatService.Infrastructure;
using Overflow.ChatService.Llm;
using Overflow.ChatService.Llm.Ollama;
using Overflow.ChatService.Llm.Search;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Tests.Infrastructure;

public sealed class FakePublisher : ITransactionalPublisher
{
    public List<object> Published { get; } = [];

    public async Task SaveAndPublishAsync(DbContext db, IReadOnlyCollection<object> events, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        Published.AddRange(events);
    }
}

public sealed class FakeChatClient : IChatClient
{
    public Func<CancellationToken, IAsyncEnumerable<ChatResponseUpdate>> Stream { get; set; } =
        ct => Updates(ct, "Hello");

    public string ResponseText { get; set; } = "Fake title";

    /// <summary>Runs while a non-streaming response is "in flight" (lets tests simulate concurrent edits).</summary>
    public Func<Task>? OnResponse { get; set; }

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (OnResponse is not null)
        {
            await OnResponse();
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, ResponseText));
    }

    public IReadOnlyList<ChatMessage> LastMessages { get; private set; } = [];
    public ChatOptions? LastOptions { get; private set; }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        LastMessages = messages.ToList();
        LastOptions = options;
        return Stream(cancellationToken);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() { }

    public static async IAsyncEnumerable<ChatResponseUpdate> Updates(
        [EnumeratorCancellation] CancellationToken ct, params string[] chunks)
    {
        foreach (var chunk in chunks)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);
        }
    }

    public static ChatResponseUpdate Usage(long input, long output) =>
        new() { Contents = [new UsageContent(new UsageDetails { InputTokenCount = input, OutputTokenCount = output })] };
}

public sealed class FakeModelRegistry(FakeChatClient client) : IModelRegistry
{
    public const string ModelA = "model-a";
    public const string ModelB = "model-b";
    public const string ModelHidden = "model-hidden";

    public string DefaultModelId => ModelA;

    public IReadOnlyList<ChatModelOptions> Models { get; } =
    [
        new() { Id = ModelA, Provider = "ollama", DisplayName = "A", ContextWindow = 8192 },
        new() { Id = ModelB, Provider = "ollama", DisplayName = "B", ContextWindow = 8192, SupportsTools = true },
        new() { Id = ModelHidden, Provider = "ollama", DisplayName = "Hidden", ContextWindow = 8192, AdminOnly = true },
    ];

    public ChatModelOptions? FindFor(string modelId, bool isAdmin) =>
        Find(modelId) is { } m && (isAdmin || !m.AdminOnly) ? m : null;

    public IReadOnlyList<ChatModelOptions> ModelsFor(bool isAdmin) =>
        isAdmin ? Models : [.. Models.Where(m => !m.AdminOnly)];

    public ChatModelOptions? Find(string modelId) => Models.FirstOrDefault(m => m.Id == modelId);

    public bool FailOnGetClient { get; set; }

    public IChatClient GetClient(string modelId) =>
        FailOnGetClient ? throw new InvalidOperationException("no client")
        : Find(modelId) is null ? throw new ArgumentException(modelId) : client;

    public ChatOptions CreateOptions(string modelId, int maxOutputTokens) =>
        new() { ModelId = modelId, MaxOutputTokens = maxOutputTokens };
}

public sealed class FakeRateLimiter : IRateLimiter
{
    public RateLimitDecision Next { get; set; } = new(true, TimeSpan.Zero);
    public int Calls { get; private set; }

    public Task<RateLimitDecision> TryAcquireAsync(string userId, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(Next);
    }
}

public sealed class FakeGenerationLock : IGenerationLock
{
    public bool Busy { get; set; }
    public int Released { get; private set; }

    /// <summary>Runs while the lock is being acquired (simulates a competing request finishing meanwhile).</summary>
    public Func<Task>? OnAcquire { get; set; }

    public async Task<IAsyncDisposable?> TryAcquireAsync(string userId, CancellationToken ct)
    {
        if (OnAcquire is not null)
        {
            await OnAcquire();
        }

        return Busy ? null : new Lease(this);
    }

    private sealed class Lease(FakeGenerationLock owner) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            owner.Released++;
            return ValueTask.CompletedTask;
        }
    }
}

public sealed class FakeSearchProvider : ISearchProvider
{
    public List<SearchResult> Results { get; set; } = [new("Title 1", "https://one.example/a", "First snippet")];
    public bool Throw { get; set; }
    public List<string> Queries { get; } = [];

    /// <summary>Runs while a search is "in flight" (lets tests simulate a slow provider).</summary>
    public Func<CancellationToken, Task>? OnSearch { get; set; }

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken ct)
    {
        Queries.Add(query);
        if (OnSearch is not null)
        {
            await OnSearch(ct);
        }

        return Throw ? throw new SearchProviderException("down") : Results;
    }
}

public sealed class FakeSearchQuota : ISearchQuota
{
    public bool Allowed { get; set; } = true;
    public int Calls { get; private set; }

    public Task<bool> TryAcquireAsync(string userId, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(Allowed);
    }
}

public sealed class FakeSearchSessionFactory : ISearchSessionFactory
{
    public FakeSearchProvider Provider { get; } = new();
    public FakeSearchQuota Quota { get; } = new();

    public SearchSession Create(string userId) =>
        new(Provider, Quota, new SearchOptions { Url = "http://searxng:8080" }, userId);
}

public sealed class FakeSnapshotRefresh : Overflow.ChatService.Llm.Catalog.IModelSnapshotRefresh
{
    public int Calls { get; private set; }

    public Task RefreshAsync(CancellationToken ct)
    {
        Calls++;
        return Task.CompletedTask;
    }
}

public sealed class FakeOllamaAdmin : IOllamaAdmin
{
    public List<OllamaModelInfo> Installed { get; set; } = [];
    public bool ThrowOnList { get; set; }
    public bool ThrowOnPull { get; set; }
    public List<string> Deleted { get; } = [];
    public List<PullProgress> Progress { get; set; } = [new("pulling manifest", 0, 0), new("downloading", 50, 100), new("success", 100, 100)];

    /// <summary>Awaited inside the pull stream (lets tests keep a pull "running").</summary>
    public Func<CancellationToken, Task>? OnPull { get; set; }

    public Task<IReadOnlyList<OllamaModelInfo>> ListInstalledAsync(CancellationToken ct) =>
        ThrowOnList ? throw new HttpRequestException("ollama down") : Task.FromResult<IReadOnlyList<OllamaModelInfo>>(Installed);

    public async IAsyncEnumerable<PullProgress> PullAsync(string name, [EnumeratorCancellation] CancellationToken ct)
    {
        if (OnPull is not null)
        {
            await OnPull(ct);
        }

        if (ThrowOnPull)
        {
            throw new HttpRequestException("pull failed");
        }

        foreach (var p in Progress)
        {
            yield return p;
        }
    }

    public Task DeleteAsync(string name, CancellationToken ct)
    {
        Deleted.Add(name);
        return Task.CompletedTask;
    }
}

public sealed class FakeHostLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime
{
    private readonly CancellationTokenSource _stopping = new();
    public CancellationToken ApplicationStarted => CancellationToken.None;
    public CancellationToken ApplicationStopping => _stopping.Token;
    public CancellationToken ApplicationStopped => CancellationToken.None;
    public void StopApplication() => _stopping.Cancel();
}

public sealed class FakePageReader : IPageReader
{
    public Dictionary<string, string?> Pages { get; } = [];
    public List<string> Requested { get; } = [];
    public Func<CancellationToken, Task>? OnRead { get; set; }

    public async Task<string?> ReadAsync(string url, int maxChars, CancellationToken ct)
    {
        Requested.Add(url);
        if (OnRead is not null)
        {
            await OnRead(ct);
        }

        return Pages.GetValueOrDefault(url);
    }
}
