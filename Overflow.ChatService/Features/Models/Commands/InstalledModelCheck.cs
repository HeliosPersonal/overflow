using CSharpFunctionalExtensions;
using Overflow.ChatService.Llm.Ollama;

namespace Overflow.ChatService.Features.Models.Commands;

internal static class InstalledModelCheck
{
    /// <summary>Success when Ollama has the model; model_not_installed otherwise, ollama_unavailable if Ollama cannot be reached.</summary>
    public static async Task<UnitResult<ChatError>> EnsureInstalledAsync(IOllamaAdmin ollama, string modelId, CancellationToken ct)
    {
        try
        {
            var installed = await ollama.ListInstalledAsync(ct);
            return installed.Any(m => m.Name == modelId)
                ? UnitResult.Success<ChatError>()
                : DomainErrors.ModelNotInstalled;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return DomainErrors.OllamaUnavailable;
        }
    }
}
