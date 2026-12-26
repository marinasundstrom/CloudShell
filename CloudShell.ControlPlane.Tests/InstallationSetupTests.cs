using CloudShell.Abstractions.Authentication;
using CloudShell.Abstractions.Authorization;
using Microsoft.AspNetCore.Http;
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

    private CloudShellInstallationSetup Signup()
    {
        var host = Host();
        host.Configuration["CloudShell:TenantSignup:Enabled"] = "true";
        host.Configuration["CloudShell:TenantSignup:InstallationId"] = "team";
        return new(host);
    }

    [Fact]
    public async Task SignupRequiresOptInAndSingleUseEmailVerification()
    {
        var disabled = new CloudShellInstallationSetup(Host());
        Assert.False(disabled.SignupEnabled);
        Assert.Null(await disabled.RequestSignupAsync(Email, (_, _) => throw new Exception()));
        Assert.False(await disabled.CompleteSignupAsync("unknown", "code", Password));
        var setup = Signup();
        string code = "";
        var id = await setup.RequestSignupAsync(Email, (_, value) => { code = value; return Task.CompletedTask; });
        Assert.NotNull(id);
        Assert.False(await setup.CompleteSignupAsync(id, "wrong", Password));
        Assert.False(await setup.CompleteSignupAsync(id, code, Password));
        Assert.Null(setup.PendingPlan);
        Assert.Empty(root.GetFiles("*.db", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task OnlyFirstVerifiedUserBecomesTenantOwnerAndCanManageInvitedMembers()
    {
        var setup = Signup();
        string first = "", second = "";
        var a = await setup.RequestSignupAsync(Email, (_, value) => { first = value; return Task.CompletedTask; });
        var b = await setup.RequestSignupAsync("second@example.test", (_, value) => { second = value; return Task.CompletedTask; });
        Assert.True(await setup.CompleteSignupAsync(a!, first, Password));
        Assert.False(await setup.CompleteSignupAsync(b!, second, Password));
        Assert.False(Signup().SignupEnabled);
        var host = Host();
        CloudShellInstallationSetup.Load(host);
        host.AddCloudShellControlPlane();
        await using var app = host.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var users = services.GetRequiredService<UserManager<IdentityUser>>();
        var owner = Assert.Single(users.Users);
        Assert.True(owner.EmailConfirmed);
        Assert.Equal("CloudShell.TenantOwner", Assert.Single(await users.GetRolesAsync(owner)));
        var principal = await services.GetRequiredService<SignInManager<IdentityUser>>().CreateUserPrincipalAsync(owner);
        Assert.True(services.GetRequiredService<EnvironmentAdmission>().Allows(principal));
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = principal };
        try
        {
            var auth = services.GetRequiredService<ICloudShellAuthorizationService>();
            Assert.True(auth.HasPermission(CloudShellPermissions.Administration.InviteMembers));
            Assert.True(auth.HasPermission(CloudShellPermissions.Resources.Manage));
            Assert.False(auth.HasPermission(CloudShellPermissions.Administration.ReadServiceDirectory));
            Assert.False(auth.HasPermission(CloudShellPermissions.ControlPlane.Configure));
            Assert.False(auth.HasPermission(CloudShellPermissions.All));
            var invitations = services.GetRequiredService<ITenantInvitations>();
            const string invited = "member@example.test";
            var code = await invitations.InviteAsync(invited, TenantAccessLevel.Reader);
            Assert.NotNull(code);
            Assert.True(await invitations.AcceptAsync(invited, code, Password));
            Assert.True(await invitations.SetAccessAsync(invited, TenantAccessLevel.Contributor));
            Assert.False(await invitations.SetAccessAsync(Email, null));
            Assert.False(await invitations.SetAccessAsync(invited, (TenantAccessLevel)99));
        }
        finally { accessor.HttpContext = null; }
    }

    [Fact]
    public async Task InterruptedSignupPinsOwnerAndCannotBecomeAdministratorSetup()
    {
        var host = Host();
        host.Configuration["CloudShell:TenantSignup:Enabled"] = "true";
        host.Configuration["CloudShell:TenantSignup:InstallationId"] = "team";
        host.Configuration["CloudShell:ResourceStorage:FilesRoot"] = root.CreateSubdirectory("mounted").FullName;
        host.Configuration["CloudShell:ResourceStorage:FilesRootId"] = "work";
        var setup = new CloudShellInstallationSetup(host);
        string code = "";
        var id = await setup.RequestSignupAsync(Email, (_, value) => { code = value; return Task.CompletedTask; });
        await Assert.ThrowsAsync<IOException>(() => setup.CompleteSignupAsync(id!, code, Password));
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.InstallAsync(setup.PendingPlan!, Email, Password));
        var other = await setup.RequestSignupAsync("second@example.test", (_, value) => { code = value; return Task.CompletedTask; });
        await Assert.ThrowsAsync<InvalidOperationException>(() => setup.CompleteSignupAsync(other!, code, Password));
    }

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
