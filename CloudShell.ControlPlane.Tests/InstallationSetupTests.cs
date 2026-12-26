using CloudShell.Abstractions.Hosting;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace CloudShell.ControlPlane.Tests;

public sealed class InstallationSetupTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private WebApplicationBuilder Host() => WebApplication.CreateBuilder(new WebApplicationOptions
    {
        ContentRootPath = root.FullName,
        Args = ["--hostBuilder:reloadConfigOnChange=false"]
    });

    private const string Email = "owner@example.test";
    private const string Password = "OnlyForTests.123";
    private readonly InstallationPlan plan = new("team", "test", "alpha", true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProvisioningPersistsOneAdministratorAndRestoresTheSameDestination(bool tenant)
    {
        var setup = new CloudShellInstallationSetup(Host());
        var assignment = tenant ? plan : plan with { TenantId = null, EnableCliLogin = false };
        await setup.InstallAsync(assignment, Email, Password);
        var settings = File.ReadAllText(Assert.Single(root.GetFiles("installation.json", SearchOption.AllDirectories)).FullName);
        Assert.DoesNotContain(Email, settings);
        Assert.DoesNotContain(Password, settings);
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.InstallAsync(assignment, "other@example.test", Password));
        var host = Host();
        CloudShellInstallationSetup.Load(host);
        Assert.Equal("team", host.Configuration["CloudShell:Installation:Id"]);
        Assert.Equal("false", host.Configuration["Authentication:AllowLocalSetup"]);
        Assert.Equal(tenant.ToString(), host.Configuration["Authentication:CliLogin:Enabled"]);
        host.AddCloudShellControlPlane();
        await using var app = host.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var users = services.GetRequiredService<UserManager<IdentityUser>>();
        var admin = Assert.Single(users.Users);
        Assert.True(await users.IsInRoleAsync(admin, "CloudShell.Administrator"));
        Assert.True(await users.CheckPasswordAsync(admin, Password));
        var files = services.GetRequiredService<IResourceStorage>().GetFileDirectory("installation");
        Assert.Contains(tenant ? "tenant-" : "environments", files);
        if (!tenant) return;
        var admission = services.GetRequiredService<EnvironmentAdmission>();
        var cookie = await services.GetRequiredService<SignInManager<IdentityUser>>().CreateUserPrincipalAsync(admin);
        Assert.True(admission.Allows(cookie));
        var authority = services.GetRequiredService<BuiltInAuthorityTokenService>();
        var bearer = authority.IssueToken([new Claim(ClaimTypes.NameIdentifier, admin.Id)], "cloudshell-control-plane", []);
        Assert.True(admission.Allows(authority.ValidateToken(bearer.AccessToken)!));
    }

    [Fact]
    public async Task FailedPreparationPinsTheAssignmentAndCanBeResumed()
    {
        var host = Host();
        var share = root.CreateSubdirectory("mounted");
        host.Configuration["CloudShell:ResourceStorage:FilesRoot"] = share.FullName;
        host.Configuration["CloudShell:ResourceStorage:FilesRootId"] = "work";
        var setup = new CloudShellInstallationSetup(host);
        await Assert.ThrowsAsync<IOException>(() => setup.InstallAsync(plan, Email, Password));
        Assert.Equal(plan, setup.PendingPlan);
        Assert.Throws<InvalidOperationException>(() => CloudShellInstallationSetup.Load(Host()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.InstallAsync(plan with { TenantId = "other" }, Email, Password));
        File.WriteAllText(Path.Combine(share.FullName, ".cloudshell-root-id"), "work");
        await setup.InstallAsync(plan, Email, Password);
        Assert.Null(setup.PendingPlan);
        Assert.NotEmpty(share.GetDirectories("tenant-*"));
    }

    [Fact]
    public async Task InvalidInputAndExistingConfigurationDoNotCreateAssignments()
    {
        var host = Host();
        var setup = new CloudShellInstallationSetup(host);
        await Assert.ThrowsAsync<ArgumentException>(() => setup.InstallAsync(plan, Email, "weak"));
        await Assert.ThrowsAsync<ArgumentException>(() => setup.InstallAsync(plan with { EnvironmentId = "../bad" }, Email, Password));
        using (setup.Acquire()) Assert.Throws<IOException>(() => setup.Acquire());
        host.Configuration["CloudShell:EnvironmentId"] = "existing";
        Assert.Throws<InvalidOperationException>(() => new CloudShellInstallationSetup(host).Acquire());
        Assert.Null(setup.PendingPlan);
    }

    public void Dispose() => root.Delete(true);
}
