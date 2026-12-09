namespace Overflow.ChatService;

public static class ChatPolicies
{
    /// <summary>Authenticated, non-guest user (guests must upgrade their account first).</summary>
    public const string FullAccount = "FullAccount";
}
