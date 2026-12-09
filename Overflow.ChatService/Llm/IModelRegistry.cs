using Microsoft.Extensions.AI;
using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm;

public interface IModelRegistry
{
    string DefaultModelId { get; }
    IReadOnlyList<ChatModelOptions> Models { get; }
    ChatModelOptions? Find(string modelId);
    IChatClient GetClient(string modelId);
    ChatOptions CreateOptions(string modelId, int maxOutputTokens);
}
