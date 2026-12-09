namespace Overflow.Contracts;

public record ChatTopicCreated(Guid TopicId, string UserId, string ModelId, DateTime Created);
