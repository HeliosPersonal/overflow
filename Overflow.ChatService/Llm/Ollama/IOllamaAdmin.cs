namespace Overflow.ChatService.Llm.Ollama;

public sealed record OllamaModelInfo(string Name, long Size, DateTime ModifiedAt);

public sealed record PullProgress(string Status, long Completed, long Total);

/// <summary>Administration of the shared Ollama server (list installed models, pull, delete).</summary>
public interface IOllamaAdmin
{
    Task<IReadOnlyList<OllamaModelInfo>> ListInstalledAsync(CancellationToken ct);
    IAsyncEnumerable<PullProgress> PullAsync(string name, CancellationToken ct);
    Task DeleteAsync(string name, CancellationToken ct);
}
