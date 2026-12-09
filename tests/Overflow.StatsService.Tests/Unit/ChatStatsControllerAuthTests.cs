using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Overflow.StatsService.Controllers;

namespace Overflow.StatsService.Tests.Unit;

public class ChatStatsControllerAuthTests
{
    private static MethodInfo Action(string name) =>
        typeof(ChatStatsController).GetMethod(name) ?? throw new InvalidOperationException(name);

    [Fact]
    public void Public_IsAnonymous() =>
        Assert.NotNull(Action(nameof(ChatStatsController.GetPublic)).GetCustomAttribute<AllowAnonymousAttribute>());

    [Fact]
    public void Me_RequiresAuthentication_ButNotAdmin()
    {
        var attr = Action(nameof(ChatStatsController.GetMe)).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Null(attr.Roles);
    }

    [Theory]
    [InlineData(nameof(ChatStatsController.GetAdminOverview))]
    [InlineData(nameof(ChatStatsController.GetAdminModels))]
    public void AdminEndpoints_RequireAdminRole(string name)
    {
        var attr = Action(name).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Equal("admin", attr.Roles);
    }

    [Fact]
    public void ControllerItself_HasNoBlanketAuthorize() =>
        Assert.Null(typeof(ChatStatsController).GetCustomAttribute<AuthorizeAttribute>());
}
