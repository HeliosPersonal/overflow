namespace Overflow.Contracts;

public record ChatTopicDeleted(Guid TopicId, string UserId, DateTime Deleted);
