using Overflow.ChatService.Options;

namespace Overflow.ChatService.Llm.Catalog;

/// <summary>Immutable view of the enabled catalog models plus the default model id.</summary>
public sealed record ModelSnapshot(IReadOnlyList<ChatModelOptions> Models, string DefaultModelId)
{
    public static ModelSnapshot FromOptions(ChatModelsOptions options) => new(options.Models, options.Default);
}

public sealed class ModelSnapshotHolder(ModelSnapshot initial)
{
    private volatile ModelSnapshot _current = initial;

    public ModelSnapshot Current => _current;

    public void Set(ModelSnapshot snapshot) => _current = snapshot;
}
