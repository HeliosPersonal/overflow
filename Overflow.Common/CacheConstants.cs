namespace Overflow.Common;

public static class CacheKeys
{
    public static string ChatPublic(int days) => $"stats:chat-public:{days}";
}

public static class CacheTags
{
    public const string ChatPublic = "chat-public";
}