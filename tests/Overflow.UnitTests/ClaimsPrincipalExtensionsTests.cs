using System.Security.Claims;
using Overflow.Common.CommonExtensions;

namespace Overflow.UnitTests;

public class ClaimsPrincipalExtensionsTests
{
    private static ClaimsPrincipal WithClaim(string type, string value) =>
        new(new ClaimsIdentity([new Claim(type, value)], "test"));

    [Theory]
    [InlineData(ClaimTypes.Email)]
    [InlineData("email")]
    public void IsAnonymousGuest_TrueForAnonymousDomain(string claimType)
    {
        Assert.True(WithClaim(claimType, "anon_abc@anonymous.overflow.local").IsAnonymousGuest());
    }

    [Fact]
    public void IsAnonymousGuest_IsCaseInsensitive()
    {
        Assert.True(WithClaim("email", "ANON_X@ANONYMOUS.OVERFLOW.LOCAL").IsAnonymousGuest());
    }

    [Fact]
    public void IsAnonymousGuest_FalseForRealEmail()
    {
        Assert.False(WithClaim("email", "dev@example.com").IsAnonymousGuest());
    }

    [Fact]
    public void IsAnonymousGuest_FalseWithoutEmail()
    {
        Assert.False(new ClaimsPrincipal(new ClaimsIdentity()).IsAnonymousGuest());
    }
}
