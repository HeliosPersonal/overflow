using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using OllamaSharp;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Ollama;

public sealed class OllamaAdminClient : IOllamaAdmin, IDisposable
{
    private readonly HttpClient _http;
    private readonly OllamaApiClient _client;

    public OllamaAdminClient(IOptions<OllamaProviderOptions> ollama)
    {
        // Pulls take minutes: no HttpClient timeout (same reasoning as ModelRegistry).
        _http = new HttpClient { BaseAddress = new Uri(ollama.Value.Url), Timeout = Timeout.InfiniteTimeSpan };
        _client = new OllamaApiClient(_http);
    }

    public async Task<IReadOnlyList<OllamaModelInfo>> ListInstalledAsync(CancellationToken ct) =>
        [.. (await _client.ListLocalModelsAsync(ct)).Select(m => new OllamaModelInfo(m.Name, m.Size, m.ModifiedAt))];

    public async IAsyncEnumerable<PullProgress> PullAsync(string name, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var response in _client.PullModelAsync(name, ct))
        {
            if (response is not null)
            {
                yield return new PullProgress(response.Status ?? "", response.Completed, response.Total);
            }
        }
    }

    public Task DeleteAsync(string name, CancellationToken ct) => _client.DeleteModelAsync(name, ct);

    public void Dispose() => _http.Dispose();
}
