using System.Security.Claims;
using CloudShell.Abstractions.Authorization;
using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Tests;

public sealed class LiveRoleGrantTests
{
    [Fact]
    public void ReloadReplacesRolePermissionsAndScopesWithoutChangingLoginOrEnablingBypass()
    {
        const string permission = "Authentication:RolePermissions:Operator:0";
        const string group = "Authentication:RoleResourceGroups:Operator:0";
        var config = new ConfigurationManager
        {
            ["Authentication:Mode"] = "Secret",
            ["Authentication:Secret"] = Guid.NewGuid().ToString("N"),
            [permission] = CloudShellPermissions.Resources.Read,
            [group] = "orders"
        };
        var services = new ServiceCollection();
        services.AddCloudShellAuthentication(config);
        using var root = services.BuildServiceProvider();
        using var scope = root.CreateScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Operator")], "test"))
        };
        var auth = scope.ServiceProvider.GetRequiredService<ICloudShellAuthorizationService>();
        bool Read(string id) => auth.CanAccessResource("app", id, CloudShellPermissions.Resources.Read);
        Assert.True(Read("orders"));
        Assert.False(Read("billing"));

        config["Authentication:Enabled"] = "false";
        config[group] = "billing";
        ((IConfigurationRoot)config).Reload();
        Assert.True(auth.IsAuthenticated);
        Assert.False(Read("orders"));
        Assert.True(Read("billing"));
        Assert.False(auth.HasPermission(CloudShellPermissions.Resources.Manage));

        config[permission] = CloudShellPermissions.Shell.Read;
        ((IConfigurationRoot)config).Reload();
        Assert.False(Read("billing"));
        Assert.False(auth.CanAccessResourceGroup("billing", CloudShellPermissions.Resources.Read));
        Assert.True(auth.HasPermission(CloudShellPermissions.Shell.Read));
        config[permission] = CloudShellPermissions.Resources.Read;
        ((IConfigurationRoot)config).Reload();
        Assert.True(Read("billing"));
    }
}
