namespace Overflow.Contracts;

public record ChatMessageRated(
    Guid MessageId,
    string UserId,
    string ModelId,
    ChatRating? Previous,
    ChatRating? Current,
    DateTime Rated);
