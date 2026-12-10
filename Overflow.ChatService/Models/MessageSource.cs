namespace Overflow.ChatService.Models;

/// <summary>One web source cited by an assistant message; stored as JSON on the message.</summary>
public class MessageSource
{
    public required string Title { get; set; }
    public required string Url { get; set; }
    public required string Snippet { get; set; }
}
