using System.Security.Claims;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Shell;
using CloudShell.ControlPlane.Hosting;
using Microsoft.AspNetCore.Components.Authorization;
using CloudShell.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.Abstractions.Tests;

public sealed class UiHostAdministrationTests
{
    private sealed class Login(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(principal));
    }

    [Fact]
    public async Task ScopedLocalShellSettingsSeparateIdenticalSubjectsFromDifferentIssuers()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = root.FullName });
            builder.Configuration["CloudShell:EnvironmentId"] = "test";
            builder.Configuration["Authentication:Mode"] = "Secret";
            builder.Configuration["Authentication:Secret"] = Guid.NewGuid().ToString();
            builder.AddCloudShellControlPlane();
            builder.AddCloudShellUi();
            builder.Services.AddScoped<AuthenticationStateProvider>(sp =>
                new Login(sp.GetRequiredService<IHttpContextAccessor>().HttpContext!.User));
            await using var app = builder.Build();
            var accessor = app.Services.GetRequiredService<IHttpContextAccessor>();
            foreach (var issuer in new[] { "one", "two" })
            {
                accessor.HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim("sub", "alice", ClaimValueTypes.String, issuer)], "cookie"))
                };
                await using var scope = app.Services.CreateAsyncScope();
                var settings = scope.ServiceProvider.GetRequiredService<ICloudShellLocalUserSettingsProvider>();
                Assert.Null(await settings.GetSettingAsync("color"));
                await settings.SetSettingAsync("color", issuer);
                Assert.Equal(issuer, (await settings.GetSettingAsync("color"))!.Value);
            }
            accessor.HttpContext = null;
            Assert.Equal(2, root.GetFiles("environment-settings.json", SearchOption.AllDirectories).Length);
        }
        finally { root.Delete(true); }
    }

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
