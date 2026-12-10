using Microsoft.Extensions.AI;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm;

public interface IModelRegistry
{
    string DefaultModelId { get; }
    IReadOnlyList<ChatModelOptions> Models { get; }
    ChatModelOptions? Find(string modelId);
    /// <summary>The model if it exists, is enabled and visible to this caller; otherwise null.</summary>
    ChatModelOptions? FindFor(string modelId, bool isAdmin);
    /// <summary>Enabled models visible to this caller.</summary>
    IReadOnlyList<ChatModelOptions> ModelsFor(bool isAdmin);
    IChatClient GetClient(string modelId);
    ChatOptions CreateOptions(string modelId, int maxOutputTokens);
}
