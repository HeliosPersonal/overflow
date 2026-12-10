namespace Overflow.ChatService.Llm;

public static class ModelResolution
{
    /// <summary>
    /// The model for a request: the explicit one, else the topic's default if it is still available to this
    /// caller (it may have been disabled, hidden or deleted since), else the catalog default.
    /// </summary>
    public static string Resolve(IModelRegistry models, string? requested, string topicDefault, bool isAdmin) =>
        requested ?? (models.FindFor(topicDefault, isAdmin) is not null ? topicDefault : models.DefaultModelId);
}
