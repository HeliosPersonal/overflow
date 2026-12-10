namespace Overflow.ChatService;

public enum ChatErrorKind { Validation, NotFound, Conflict, RateLimited, Unavailable }

public sealed record ChatError(ChatErrorKind Kind, string Code, string Message, TimeSpan? RetryAfter = null);

public static class DomainErrors
{
    public static readonly ChatError TopicNotFound = new(ChatErrorKind.NotFound, "topic_not_found", "Topic not found.");
    public static readonly ChatError MessageNotFound = new(ChatErrorKind.NotFound, "message_not_found", "Message not found.");
    public static readonly ChatError ToolsNotSupported = new(ChatErrorKind.Validation, "tools_not_supported", "This model cannot use web search.");
    public static readonly ChatError UnknownModel = new(ChatErrorKind.Validation, "unknown_model", "Unknown model.");
    public static readonly ChatError ContentRequired = new(ChatErrorKind.Validation, "content_required", "Message cannot be empty.");
    public static readonly ChatError ContentTooLong = new(ChatErrorKind.Validation, "content_too_long", "Message is too long.");
    public static readonly ChatError TitleInvalid = new(ChatErrorKind.Validation, "title_invalid", "Title must be 1–120 characters.");
    public static readonly ChatError NotLatestTurn = new(ChatErrorKind.Validation, "not_latest_turn", "Only the latest answer can be regenerated.");
    public static readonly ChatError NotAssistantMessage = new(ChatErrorKind.Validation, "not_assistant_message", "Only assistant messages can be rated.");
    public static readonly ChatError GenerationInProgress = new(ChatErrorKind.Conflict, "generation_in_progress", "A reply is already being generated.");

    public static readonly ChatError ModelNotFound = new(ChatErrorKind.NotFound, "model_not_found", "Model not found.");
    public static readonly ChatError ModelExists = new(ChatErrorKind.Conflict, "model_exists", "A model with this id already exists.");
    public static readonly ChatError ModelConflict = new(ChatErrorKind.Conflict, "model_conflict", "The model was changed by someone else. Reload and try again.");
    public static readonly ChatError ModelIsDefault = new(ChatErrorKind.Validation, "model_is_default", "The default model cannot be disabled, hidden or deleted. Choose another default first.");
    public static readonly ChatError ModelNotInstalled = new(ChatErrorKind.Validation, "model_not_installed", "Pull the model into Ollama before enabling it or making it the default.");
    public static readonly ChatError PullInProgress = new(ChatErrorKind.Conflict, "pull_in_progress", "This model is already being pulled.");
    public static readonly ChatError ModelStillEnabled = new(ChatErrorKind.Validation, "model_enabled", "Disable the model in the catalog before deleting its weights.");
    public static readonly ChatError OllamaUnavailable = new(ChatErrorKind.Unavailable, "ollama_unavailable", "Ollama is not reachable right now.");
    public static readonly ChatError ModelDefaultInvalid = new(ChatErrorKind.Validation, "model_default_invalid", "The default model must be enabled and visible to everyone.");

    public static ChatError ModelInvalid(string message) => new(ChatErrorKind.Validation, "model_invalid", message);

    public static readonly ChatError TopicLimitReached = new(ChatErrorKind.RateLimited, "topic_limit_reached", "Topic limit reached. Delete some chats to create new ones.");

    public static ChatError RateLimited(TimeSpan retryAfter) =>
        new(ChatErrorKind.RateLimited, "rate_limited", "Too many messages. Try again later.", retryAfter);
}
