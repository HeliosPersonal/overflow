using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Overflow.ChatService.Controllers;

namespace Overflow.ChatService.Tests.Unit;

/// <summary>Authorization is per controller here (no default-deny fallback), so a missing attribute would expose the admin API.</summary>
public class AdminControllersAuthorizationTests
{
    [Theory]
    [InlineData(typeof(AdminModelsController))]
    [InlineData(typeof(AdminOllamaController))]
    public void AdminControllers_RequireTheAdminRole_AndAFullAccount(Type controller)
    {
        var authorize = controller.GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(authorize);
        Assert.Equal("admin", authorize.Roles);
        Assert.Equal(ChatPolicies.FullAccount, authorize.Policy);
    }
}
