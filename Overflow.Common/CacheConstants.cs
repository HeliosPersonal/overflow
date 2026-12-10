namespace Overflow.Common;

public static class CacheKeys
{
    public static string ChatPublic(int days, string timeZone = "UTC") => $"stats:chat-public:{days}:{timeZone}";
}

public static class CacheTags
{
    public const string ChatPublic = "chat-public";
}