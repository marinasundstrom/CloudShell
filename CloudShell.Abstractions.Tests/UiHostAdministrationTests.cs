using System.Security.Claims;
using CloudShell.Abstractions.Authorization;
using CloudShell.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.Abstractions.Tests;

public sealed class UiHostAdministrationTests
{
    [Theory]
    [InlineData("CloudShell.ShellAdministrator", true)]
    [InlineData("CloudShell.ControlPlaneAdministrator", false)]
    [InlineData("CloudShell.Reader", false)]
    [InlineData(null, false)]
    public async Task StandaloneShellAdministrationChecksTheUiPrincipal(string? role, bool allowed)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Authentication:Enabled"] = "true";
        builder.AddCloudShellUi();
        await using var app = builder.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var accessor = app.Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(role is null ? new ClaimsIdentity() :
                new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "cookie"))
        };
        var authorization = scope.ServiceProvider.GetRequiredService<ICloudShellAuthorizationService>();
        accessor.HttpContext = null;
        Assert.Equal(allowed, authorization.HasPermission(CloudShellPermissions.Shell.Configure));
        Assert.False(authorization.HasPermission(CloudShellPermissions.ControlPlane.Configure));
        Assert.False(authorization.HasPermission(CloudShellPermissions.Identity.ManageUsers));
        if (role is null) return;
        builder.Configuration[$"Authentication:RolePermissions:{role}:0"] = allowed
            ? CloudShellPermissions.Shell.Read : CloudShellPermissions.Shell.Configure;
        ((IConfigurationRoot)builder.Configuration).Reload();
        Assert.Equal(!allowed, authorization.HasPermission(CloudShellPermissions.Shell.Configure));
    }
}
