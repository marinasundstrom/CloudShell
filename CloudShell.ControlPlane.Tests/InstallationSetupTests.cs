using CloudShell.Abstractions.Authentication;
using CloudShell.Abstractions.Authorization;
using Microsoft.AspNetCore.Http;
using CloudShell.Abstractions.ControlPlane;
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
        host.Configuration["CloudShell:TenantSignup:EnableCliLogin"] = "true";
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
        await app.UseCloudShellControlPlaneAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var users = services.GetRequiredService<UserManager<IdentityUser>>();
        var owner = Assert.Single(users.Users);
        Assert.Null(services.GetService<ITenantSignInMethods>());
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

    private const string Issuer = "https://identity.example.test/realms/team";
    private WebApplicationBuilder ProviderHost()
    {
        var host = Host();
        host.Configuration["CloudShell:TenantSignup:Enabled"] = "true";
        host.Configuration["CloudShell:TenantSignup:Provider"] = "OpenIdConnect";
        host.Configuration["CloudShell:TenantSignup:PublicOrigin"] = "https://team.example.test";
        host.Configuration["CloudShell:TenantSignup:InstallationId"] = "team";
        host.Configuration["Authentication:OpenIdConnect:Authority"] = Issuer;
        host.Configuration["Authentication:OpenIdConnect:ClientId"] = "portal";
        return host;
    }

    private static ClaimsPrincipal External(string subject, string email, string issuer = Issuer, bool verified = true) =>
        new(new ClaimsIdentity([
            new Claim("sub", subject, ClaimValueTypes.String, issuer),
            new Claim("email", email, ClaimValueTypes.String, issuer),
            new Claim("email_verified", verified.ToString(), ClaimValueTypes.Boolean, issuer),
            new Claim(ClaimTypes.Role, "CloudShell.Administrator")
        ], "oidc"));

    [Fact]
    public async Task ExternalEnrollmentRequiresVerifiedIdentityAndNeverAdoptsAccountsByEmail()
    {
        var setup = new CloudShellInstallationSetup(ProviderHost());
        Assert.Null(await setup.RequestSignupAsync(Email, (_, _) => throw new Exception()));
        Assert.False(await setup.CompleteExternalSignupAsync(External("owner", Email, verified: false)));
        Assert.False(await setup.CompleteExternalSignupAsync(External("owner", Email, "https://another.test")));
        var duplicate = External("owner", Email);
        ((ClaimsIdentity)duplicate.Identity!).AddClaim(new("sub", "other", ClaimValueTypes.String, Issuer));
        Assert.False(await setup.CompleteExternalSignupAsync(duplicate));
        Assert.True(await setup.CompleteExternalSignupAsync(External("owner", Email)));
        Assert.False(await setup.CompleteExternalSignupAsync(External("other", Email)));
        var changed = ProviderHost();
        changed.Configuration["Authentication:OpenIdConnect:ClientId"] = "other";
        Assert.Throws<InvalidOperationException>(() => CloudShellInstallationSetup.Load(changed));
        var host = ProviderHost();
        host.Configuration["CloudShell:TenantSignup:Enabled"] = "false";
        CloudShellInstallationSetup.Load(host);
        host.AddCloudShellControlPlane();
        await using var app = host.Build();
        await app.UseCloudShellControlPlaneAsync();
        var owner = await PrincipalAsync(app, Email);
        Assert.True(owner.IsInRole("CloudShell.TenantOwner"));
        Assert.False(owner.IsInRole("CloudShell.Administrator"));
        var accessor = app.Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = owner };
        await using var scope = app.Services.CreateAsyncScope();
        var invitations = scope.ServiceProvider.GetRequiredService<ITenantInvitations>();
        var members = scope.ServiceProvider.GetRequiredService<IExternalTenantMembership>();
        const string invited = "member@example.test";
        var code = await invitations.InviteAsync(invited, TenantAccessLevel.Reader);
        Assert.NotNull(code);
        Assert.False(await invitations.AcceptAsync(invited, code, Password));
        Assert.False(await members.AcceptExternalAsync(External("member", invited, verified: false), code));
        Assert.False(await members.AcceptExternalAsync(External("member", Email), code));
        Assert.False(await members.AcceptExternalAsync(External("member", invited, "https://other.invalid"), code));
        Assert.False(await members.AcceptExternalAsync(External("owner", invited), code));
        Assert.False(await members.AcceptExternalAsync(External("member", invited), "wrong"));
        Assert.True(await members.AcceptExternalAsync(External("member", invited), code));
        Assert.False(await members.AcceptExternalAsync(External("member", invited), code));
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        Assert.All(users.Users, user => Assert.Null(user.PasswordHash));
        var member = await PrincipalAsync(app, invited);
        Assert.True(member.IsInRole("CloudShell.Reader"));
        Assert.False(member.IsInRole("CloudShell.Administrator"));
        var directory = await scope.ServiceProvider.GetRequiredService<IAdministrationManager>().GetMembershipDirectoryAsync();
        Assert.Equal(2, directory!.Members.Count);
        Assert.All(directory.Members, row => Assert.Equal("OpenID Connect", row.Source));
        Assert.True(await invitations.SetAccessAsync(invited, null));
        Assert.False(app.Services.GetRequiredService<EnvironmentAdmission>().Allows(member));
        accessor.HttpContext = null;
    }

    [Fact]
    public async Task ExternalTransferRequiresFreshOwnerSubjectSameSessionAndUnchangedMembership()
    {
        Assert.True(await new CloudShellInstallationSetup(ProviderHost()).CompleteExternalSignupAsync(External("owner", Email)));
        async Task<WebApplication> StartProviderAsync()
        {
            var host = ProviderHost();
            CloudShellInstallationSetup.Load(host);
            host.AddCloudShellControlPlane();
            var app = host.Build();
            await app.UseCloudShellControlPlaneAsync();
            return app;
        }
        await using var app = await StartProviderAsync();
        var owner = await PrincipalAsync(app, Email);
        var session = new Claim("cloudshell.tenant-session", "first");
        ((ClaimsIdentity)owner.Identity!).AddClaim(session);
        var accessor = app.Services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = owner };
        await using var scope = app.Services.CreateAsyncScope();
        var invitations = scope.ServiceProvider.GetRequiredService<ITenantInvitations>();
        var members = scope.ServiceProvider.GetRequiredService<IExternalTenantMembership>();
        var manager = scope.ServiceProvider.GetRequiredService<IExternalTenantOwnership>();
        var pending = app.Services.GetRequiredService<ExternalOwnerTransfers>();
        const string invited = "member@example.test";
        Assert.Null(await manager.BeginAsync(Email));
        Assert.Null(await manager.BeginAsync(invited));
        var code = await invitations.InviteAsync(invited, TenantAccessLevel.Reader);
        Assert.True(await members.AcceptExternalAsync(External("member", invited), code!));
        static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var proof = External("owner", "changed@example.test");
        var challenge = Assert.IsType<string>(await manager.BeginAsync(invited));
        Assert.False(pending.Verify(challenge, External("other", Email), Now()));
        Assert.False(pending.Verify(challenge, proof, Now()));
        Assert.False(pending.Verify((await manager.BeginAsync(invited))!, proof, Now() - 60));
        Assert.False(pending.Verify((await manager.BeginAsync(invited))!, External("owner", Email, "https://other.test"), Now()));
        Assert.Null(manager.Review());
        Assert.True(pending.Verify((await manager.BeginAsync(invited))!, proof, Now()));
        var review = Assert.IsType<TenantTransferReview>(manager.Review());
        Assert.Equal(invited, review.MemberEmail);
        var other = await PrincipalAsync(app, Email);
        ((ClaimsIdentity)other.Identity!).AddClaim(new("cloudshell.tenant-session", "second"));
        accessor.HttpContext = new DefaultHttpContext { User = other };
        await using (var second = app.Services.CreateAsyncScope())
        {
            var otherSession = second.ServiceProvider.GetRequiredService<IExternalTenantOwnership>();
            Assert.Null(otherSession.Review());
            Assert.False(await otherSession.ConfirmAsync(review.Id));
        }
        accessor.HttpContext = new DefaultHttpContext { User = owner };
        Assert.True(await invitations.SetAccessAsync(invited, null));
        Assert.Null(await manager.BeginAsync(invited));
        Assert.True(await invitations.SetAccessAsync(invited, TenantAccessLevel.Contributor));
        Assert.False(await manager.ConfirmAsync(review.Id));
        Assert.True(pending.Verify((await manager.BeginAsync(invited))!, proof, Now()));
        manager.Cancel(manager.Review()!.Id);
        Assert.Null(manager.Review());
        var member = await PrincipalAsync(app, invited);
        Assert.True(pending.Verify((await manager.BeginAsync(invited))!, proof, Now()));
        var id = manager.Review()!.Id;
        Assert.False(await manager.ConfirmAsync(review.Id));
        var recovery = scope.ServiceProvider.GetRequiredService<IExternalOwnerRecovery>();
        var beforeTransfer = Assert.IsType<string>(await recovery.BeginRecoveryAsync());
        Assert.True(await manager.ConfirmAsync(id));
        Assert.False(await recovery.CompleteRecoveryAsync(beforeTransfer, proof, Now()));
        Assert.False(await recovery.CompleteRecoveryAsync(beforeTransfer, External("member", invited), Now()));
        Assert.False(await manager.ConfirmAsync(id));
        var admission = app.Services.GetRequiredService<EnvironmentAdmission>();
        Assert.False(admission.Allows(owner));
        Assert.False(admission.Allows(member));
        accessor.HttpContext = null;
        await using var restarted = await StartProviderAsync();
        Assert.True((await PrincipalAsync(restarted, Email)).IsInRole("CloudShell.Reader"));
        Assert.True((await PrincipalAsync(restarted, invited)).IsInRole("CloudShell.TenantOwner"));
    }

    [Fact]
    public async Task ExternalRecoveryRequiresCurrentLinkedSubjectAndRotatesOnlyOnce()
    {
        Assert.True(await new CloudShellInstallationSetup(ProviderHost()).CompleteExternalSignupAsync(External("owner", Email)));
        var host = ProviderHost();
        CloudShellInstallationSetup.Load(host);
        host.AddCloudShellControlPlane();
        await using var app = host.Build();
        await app.UseCloudShellControlPlaneAsync();
        var previous = await PrincipalAsync(app, Email);
        await using var scope = app.Services.CreateAsyncScope();
        var recovery = scope.ServiceProvider.GetRequiredService<IExternalOwnerRecovery>();
        var challenge = Assert.IsType<string>(await recovery.BeginRecoveryAsync());
        var parallel = Assert.IsType<string>(await recovery.BeginRecoveryAsync());
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var proof = External("owner", "changed@example.test");
        var admission = app.Services.GetRequiredService<EnvironmentAdmission>();
        Assert.False(await recovery.CompleteRecoveryAsync(challenge, External("other", Email), now));
        Assert.False(await recovery.CompleteRecoveryAsync(challenge, External("owner", Email, "https://other.test"), now));
        Assert.False(await recovery.CompleteRecoveryAsync(challenge, proof, now - 60));
        Assert.False(await recovery.CompleteRecoveryAsync(challenge, proof, now + 300));
        Assert.False(await recovery.CompleteRecoveryAsync(challenge + "0", proof, now));
        Assert.True(admission.Allows(previous));
        Assert.True(await recovery.CompleteRecoveryAsync(challenge, proof, now));
        Assert.False(admission.Allows(previous));
        Assert.False(await recovery.CompleteRecoveryAsync(challenge, proof, now));
        Assert.False(await recovery.CompleteRecoveryAsync(parallel, proof, now));
        var current = await PrincipalAsync(app, Email);
        Assert.True(admission.Allows(current));
        Assert.True(current.IsInRole("CloudShell.TenantOwner"));
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        Assert.Null((await users.FindByEmailAsync(Email))!.PasswordHash);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LinkingRequiresBothMethodsAndConfirmationFromTheOriginalSession(bool external)
    {
        const string alternate = "https://identity.example.test/realms/alternate";
        const string address = "alternate@example.test";
        if (external)
            Assert.True(await new CloudShellInstallationSetup(ProviderHost()).CompleteExternalSignupAsync(External("owner", Email)));
        else
        {
            var setup = Signup();
            string code = "";
            var id = await setup.RequestSignupAsync(Email, (_, value) => { code = value; return Task.CompletedTask; });
            Assert.True(await setup.CompleteSignupAsync(id!, code, Password));
        }
        async Task<WebApplication> StartLinkedAsync()
        {
            var host = external ? ProviderHost() : Host();
            host.Configuration["CloudShell:TenantSignup:PublicOrigin"] = "https://team.example.test";
            host.Configuration["Authentication:LinkedOpenIdConnect:Enabled"] = "true";
            host.Configuration["Authentication:LinkedOpenIdConnect:Authority"] = alternate;
            host.Configuration["Authentication:LinkedOpenIdConnect:ClientId"] = "other";
            CloudShellInstallationSetup.Load(host);
            host.AddCloudShellControlPlane();
            var app = host.Build();
            await app.UseCloudShellControlPlaneAsync();
            return app;
        }
        static async Task<ClaimsPrincipal> SessionAsync(WebApplication app, string session)
        {
            var user = await PrincipalAsync(app, Email);
            ((ClaimsIdentity)user.Identity!).AddClaim(new("cloudshell.tenant-session", session));
            return user;
        }
        static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await using var app = await StartLinkedAsync();
        var accessor = app.Services.GetRequiredService<IHttpContextAccessor>();
        var original = await SessionAsync(app, "first");
        accessor.HttpContext = new DefaultHttpContext { User = original };
        await using var scope = app.Services.CreateAsyncScope();
        var methods = scope.ServiceProvider.GetRequiredService<ITenantSignInMethods>();
        var pending = app.Services.GetRequiredService<TenantLinkChallenges>();
        var primary = External("owner", Email);
        var secondary = External("second", address, alternate);
        Assert.Null(await methods.BeginLinkAsync(true, Password));
        Assert.Null(await methods.BeginMigrationAsync());
        if (external)
        {
            var start = (await methods.BeginLinkAsync(false, null))!;
            Assert.False(pending.VerifyAdditional(start, secondary, Now()));
            Assert.False(pending.VerifyPrimary((await methods.BeginLinkAsync(false, null))!, External("wrong", Email), Now(), out _));
        }
        else Assert.Null(await methods.BeginLinkAsync(false, "wrong"));
        async Task<string> StartLink()
        {
            var challenge = Assert.IsType<string>(await methods.BeginLinkAsync(false, external ? null : Password));
            if (external)
            {
                Assert.True(pending.VerifyPrimary(challenge, primary, Now(), out var more));
                Assert.True(more);
            }
            return challenge;
        }
        Assert.False(pending.VerifyAdditional(await StartLink(), secondary, Now() - 60));
        Assert.False(pending.VerifyAdditional(await StartLink(), primary, Now()));
        Assert.False(pending.VerifyAdditional(await StartLink(), External("second", address, alternate, false), Now()));
        Assert.True(pending.VerifyAdditional(await StartLink(), secondary, Now()));
        var review = (await methods.GetMethodsAsync())!.Review!;
        Assert.Equal(address, review.Email);
        accessor.HttpContext = new DefaultHttpContext { User = await SessionAsync(app, "other") };
        await using (var other = app.Services.CreateAsyncScope())
        {
            var another = other.ServiceProvider.GetRequiredService<ITenantSignInMethods>();
            Assert.Null((await another.GetMethodsAsync())!.Review);
            Assert.False(await another.ConfirmLinkAsync(review.Id));
        }
        accessor.HttpContext = new DefaultHttpContext { User = original };
        Assert.True(await methods.ConfirmLinkAsync(review.Id));
        Assert.False(await methods.ConfirmLinkAsync(review.Id));
        Assert.False(app.Services.GetRequiredService<EnvironmentAdmission>().Allows(original));
        accessor.HttpContext = null;

        await using var restarted = await StartLinkedAsync();
        var restored = await SessionAsync(restarted, "restored");
        Assert.True(restored.IsInRole("CloudShell.TenantOwner"));
        accessor.HttpContext = new DefaultHttpContext { User = restored };
        await using var fresh = restarted.Services.CreateAsyncScope();
        var current = fresh.ServiceProvider.GetRequiredService<ITenantSignInMethods>();
        Assert.Equal(address, (await current.GetMethodsAsync())!.LinkedEmail);
        Assert.Null(await current.BeginLinkAsync(false, Password));
        var remove = Assert.IsType<string>(await current.BeginLinkAsync(true, external ? null : Password));
        if (external)
        {
            Assert.NotNull(await fresh.ServiceProvider.GetRequiredService<IExternalOwnerRecovery>().BeginRecoveryAsync());
            Assert.True(restarted.Services.GetRequiredService<TenantLinkChallenges>().VerifyPrimary(remove, primary, Now(), out var more));
            Assert.False(more);
        }
        var unlink = (await current.GetMethodsAsync())!.Review!;
        Assert.True(unlink.Remove);
        Assert.True(await current.ConfirmLinkAsync(unlink.Id));
        Assert.False(restarted.Services.GetRequiredService<EnvironmentAdmission>().Allows(restored));
        await using var check = restarted.Services.CreateAsyncScope();
        var users = check.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var account = (await users.FindByEmailAsync(Email))!;
        if (external) Assert.Single(await users.GetLoginsAsync(account));
        else Assert.True(await users.CheckPasswordAsync(account, Password));
        accessor.HttpContext = null;
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task MigrationPreservesTheAccountAndItsGrantsAcrossRestart(bool owner, bool linkFirst)
    {
        const string alternate = "https://identity.example.test/realms/destination";
        const string invited = "member@example.test";
        Assert.True(await new CloudShellInstallationSetup(ProviderHost()).CompleteExternalSignupAsync(External("owner", Email)));

        async Task<WebApplication> Start(bool allow, string client = "target")
        {
            var host = ProviderHost();
            host.Configuration["Authentication:LinkedOpenIdConnect:Enabled"] = "true";
            host.Configuration["Authentication:LinkedOpenIdConnect:AllowMigration"] = allow.ToString();
            host.Configuration["Authentication:LinkedOpenIdConnect:Authority"] = alternate;
            host.Configuration["Authentication:LinkedOpenIdConnect:ClientId"] = client;
            CloudShellInstallationSetup.Load(host);
            host.AddCloudShellControlPlane();
            var app = host.Build();
            try { await app.UseCloudShellControlPlaneAsync(); }
            catch { await app.DisposeAsync(); throw; }
            return app;
        }
        static ClaimsPrincipal Login(WebApplication host, ClaimsPrincipal user)
        {
            ((ClaimsIdentity)user.Identity!).AddClaim(new("cloudshell.tenant-session", Guid.NewGuid().ToString("N")));
            host.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { User = user };
            return user;
        }
        static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var email = owner ? Email : invited;
        var source = External(owner ? "owner" : "member", email);
        var target = External("new-subject", "new@example.test", alternate);
        await using var app = await Start(true);
        var pending = app.Services.GetRequiredService<TenantLinkChallenges>();
        Login(app, await PrincipalAsync(app, Email));
        await using var admin = app.Services.CreateAsyncScope();
        var invitations = admin.ServiceProvider.GetRequiredService<ITenantInvitations>();
        var code = await invitations.InviteAsync(invited, TenantAccessLevel.Reader);
        Assert.NotNull(code);
        Assert.True(await admin.ServiceProvider.GetRequiredService<IExternalTenantMembership>()
            .AcceptExternalAsync(External("member", invited), code!));
        if (linkFirst)
        {
            var manager = admin.ServiceProvider.GetRequiredService<ITenantSignInMethods>();
            var link = (await manager.BeginLinkAsync(false, null))!;
            Assert.True(pending.VerifyPrimary(link, source, Now(), out _));
            Assert.True(pending.VerifyAdditional(link, target, Now()));
            Assert.True(await manager.ConfirmLinkAsync((await manager.GetMethodsAsync())!.Review!.Id));
        }
        var original = Login(app, await PrincipalAsync(app, email));
        await using var scope = app.Services.CreateAsyncScope();
        var methods = scope.ServiceProvider.GetRequiredService<ITenantSignInMethods>();
        Assert.True((await methods.GetMethodsAsync())!.CanMigrate);
        var wrong = Assert.IsType<string>(await methods.BeginMigrationAsync());
        Assert.False(pending.VerifyPrimary(wrong, External("wrong", email), Now(), out _));
        async Task<string> StartMigration()
        {
            var challenge = Assert.IsType<string>(await methods.BeginMigrationAsync());
            Assert.True(pending.VerifyPrimary(challenge, source, Now(), out var more));
            Assert.True(more);
            return challenge;
        }
        if (linkFirst)
            Assert.False(pending.VerifyAdditional(await StartMigration(), External("wrong", "new@example.test", alternate), Now()));
        Assert.False(pending.VerifyAdditional(await StartMigration(), target, Now() - 60));
        Assert.True(pending.VerifyAdditional(await StartMigration(), target, Now()));
        var review = (await methods.GetMethodsAsync())!.Review!;
        Assert.True(review.Migrate);
        var recovery = scope.ServiceProvider.GetRequiredService<IExternalOwnerRecovery>();
        var before = (await recovery.BeginRecoveryAsync())!;
        Assert.True(await methods.ConfirmLinkAsync(review.Id));
        Assert.False(await methods.ConfirmLinkAsync(review.Id));
        Assert.False(app.Services.GetRequiredService<EnvironmentAdmission>().Allows(original));
        if (owner) Assert.False(await recovery.CompleteRecoveryAsync(before, source, Now()));
        app.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = null;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Start(false, "drift"));
        await using var restarted = await Start(false);
        var restored = Login(restarted, await PrincipalAsync(restarted, email));
        Assert.Equal(original.FindFirstValue(ClaimTypes.NameIdentifier), restored.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.True(restored.IsInRole(owner ? "CloudShell.TenantOwner" : "CloudShell.Reader"));
        Assert.True(restarted.Services.GetRequiredService<EnvironmentAdmission>().Allows(restored));
        await using var fresh = restarted.Services.CreateAsyncScope();
        var access = fresh.ServiceProvider.GetRequiredService<ICloudShellAuthorizationService>();
        Assert.Equal(owner, access.HasPermission(CloudShellPermissions.Administration.ManageMembers));
        Assert.Equal(owner, access.HasPermission(CloudShellPermissions.Resources.Manage));
        Assert.True(access.HasPermission(CloudShellPermissions.Resources.Read));
        Assert.False(access.HasPermission(CloudShellPermissions.ControlPlane.Configure));
        var users = fresh.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        Assert.Equal("CloudShell.LinkedOidc", Assert.Single(await users.GetLoginsAsync((await users.FindByEmailAsync(email))!)).LoginProvider);
        var current = fresh.ServiceProvider.GetRequiredService<ITenantSignInMethods>();
        Assert.True((await current.GetMethodsAsync())!.Migrated);
        Assert.Null(await current.BeginLinkAsync(true, null));
        Assert.Null(await current.BeginMigrationAsync());
        if (owner)
        {
            var ownership = fresh.ServiceProvider.GetRequiredService<IExternalTenantOwnership>();
            var transfers = restarted.Services.GetRequiredService<ExternalOwnerTransfers>();
            Assert.False(transfers.Verify((await ownership.BeginAsync(invited))!, source, Now()));
            Assert.True(transfers.Verify((await ownership.BeginAsync(invited))!, target, Now()));
            var transferId = ownership.Review()!.Id;
            var recover = fresh.ServiceProvider.GetRequiredService<IExternalOwnerRecovery>();
            var proof = (await recover.BeginRecoveryAsync())!;
            Assert.False(await recover.CompleteRecoveryAsync(proof, source, Now()));
            Assert.True(await recover.CompleteRecoveryAsync(proof, target, Now()));
            Assert.False(await ownership.ConfirmAsync(transferId));
        }
        restarted.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = null;
    }

    [Fact]
    public async Task SwitchEnrollmentBeforeRetiringOriginalAndPreservePendingInvitations()
    {
        const string alternate = "https://identity.example.test/realms/destination";
        const string invited = "new@example.test";
        const string member = "member@example.test";
        const string prefix = "Authentication:LinkedOpenIdConnect:";
        Assert.True(await new CloudShellInstallationSetup(ProviderHost()).CompleteExternalSignupAsync(External("owner", Email)));

        async Task<WebApplication> Start(bool enroll = false, bool retire = false, bool original = true, string client = "target")
        {
            var host = ProviderHost();
            if (!original)
            {
                host.Configuration["Authentication:OpenIdConnect:Authority"] = null;
                host.Configuration["Authentication:OpenIdConnect:ClientId"] = null;
            }
            host.Configuration[prefix + "Enabled"] = "true";
            host.Configuration[prefix + "AllowMigration"] = "true";
            host.Configuration[prefix + "UseForEnrollment"] = enroll.ToString();
            host.Configuration[prefix + "RetireOriginal"] = retire.ToString();
            host.Configuration[prefix + "Authority"] = alternate;
            host.Configuration[prefix + "ClientId"] = client;
            CloudShellInstallationSetup.Load(host);
            host.AddCloudShellControlPlane();
            var app = host.Build();
            try { await app.UseCloudShellControlPlaneAsync(); }
            catch { await app.DisposeAsync(); throw; }
            return app;
        }
        static void Session(WebApplication app, ClaimsPrincipal user)
        {
            ((ClaimsIdentity)user.Identity!).AddClaim(new("cloudshell.tenant-session", Guid.NewGuid().ToString("N")));
            app.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { User = user };
        }
        async Task Change(WebApplication app, string subject, string address, bool linkOnly = false)
        {
            Session(app, await PrincipalAsync(app, address));
            await using var scope = app.Services.CreateAsyncScope();
            var methods = scope.ServiceProvider.GetRequiredService<ITenantSignInMethods>();
            var pending = app.Services.GetRequiredService<TenantLinkChallenges>();
            var challenge = Assert.IsType<string>(linkOnly
                ? await methods.BeginLinkAsync(false, null) : await methods.BeginMigrationAsync());
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Assert.True(pending.VerifyPrimary(challenge, External(subject, address), now, out var more));
            Assert.True(more);
            Assert.True(pending.VerifyAdditional(challenge, External(subject, address, alternate), now));
            Assert.True(await methods.ConfirmLinkAsync((await methods.GetMethodsAsync())!.Review!.Id));
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => Start(enroll: true, retire: true));
        string pendingCode;
        await using (var app = await Start())
        {
            Session(app, await PrincipalAsync(app, Email));
            await using var scope = app.Services.CreateAsyncScope();
            var invitations = scope.ServiceProvider.GetRequiredService<ITenantInvitations>();
            var external = scope.ServiceProvider.GetRequiredService<IExternalTenantMembership>();
            pendingCode = Assert.IsType<string>(await invitations.InviteAsync(invited, TenantAccessLevel.Reader));
            var code = await invitations.InviteAsync(member, TenantAccessLevel.Reader);
            Assert.True(await external.AcceptExternalAsync(External("member", member), code!));
            await Change(app, "member", member, linkOnly: true);
            Assert.True(await invitations.SetAccessAsync(member, null));
        }
        await using (var switched = await Start(enroll: true))
        {
            Session(switched, await PrincipalAsync(switched, Email));
            await using var scope = switched.Services.CreateAsyncScope();
            var external = scope.ServiceProvider.GetRequiredService<IExternalTenantMembership>();
            Assert.True(external.UsesLinkedEnrollment);
            Assert.Equal(2, await external.RemainingMigrationsAsync());
            Assert.False(await external.AcceptExternalAsync(External("new", invited), pendingCode));
            Assert.False(await external.AcceptExternalAsync(External("new", invited, alternate, false), pendingCode));
            await Change(switched, "owner", Email);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => Start(client: "changed"));
        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() => Start(retire: true, original: false));
        Assert.Contains("1 tenant account", blocked.Message);
        await using (var resumed = await Start())
        {
            Session(resumed, await PrincipalAsync(resumed, Email));
            await using var scope = resumed.Services.CreateAsyncScope();
            var external = scope.ServiceProvider.GetRequiredService<IExternalTenantMembership>();
            Assert.Equal(alternate, external.EnrollmentAuthority);
            Assert.False(external.OriginalRetired);
            Assert.True(await scope.ServiceProvider.GetRequiredService<ITenantInvitations>()
                .SetAccessAsync(member, TenantAccessLevel.Reader));
            await Change(resumed, "member", member);
            Assert.Equal(0, await external.RemainingMigrationsAsync());
        }
        await using (var retired = await Start(retire: true, original: false))
        {
            await using var scope = retired.Services.CreateAsyncScope();
            var external = scope.ServiceProvider.GetRequiredService<IExternalTenantMembership>();
            Assert.True(external.OriginalRetired);
            Assert.False(await external.AcceptExternalAsync(External("new", invited), pendingCode));
            Assert.True(await external.AcceptExternalAsync(External("new", invited, alternate), pendingCode));
            Assert.False(await external.AcceptExternalAsync(External("new", invited, alternate), pendingCode));
        }
        await using var restarted = await Start(original: false);
        var schemes = restarted.Services.GetRequiredService<Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider>();
        Assert.Null(await schemes.GetSchemeAsync("CloudShell.TenantOidc"));
        Assert.NotNull(await schemes.GetSchemeAsync("CloudShell.LinkedOidc"));
        Session(restarted, await PrincipalAsync(restarted, invited));
        await using var fresh = restarted.Services.CreateAsyncScope();
        Assert.Null(await fresh.ServiceProvider.GetRequiredService<IExternalTenantMembership>().RemainingMigrationsAsync());
        Assert.True((await fresh.ServiceProvider.GetRequiredService<ITenantSignInMethods>().GetMethodsAsync())!.Migrated);
        Assert.True((await PrincipalAsync(restarted, Email)).IsInRole("CloudShell.TenantOwner"));
        restarted.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = null;
    }

    private async Task<WebApplication> StartAsync()
    {
        var host = Host();
        CloudShellInstallationSetup.Load(host);
        host.AddCloudShellControlPlane();
        var app = host.Build();
        await app.UseCloudShellControlPlaneAsync();
        return app;
    }

    private static async Task<ClaimsPrincipal> PrincipalAsync(WebApplication app, string email)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var user = await users.FindByEmailAsync(email);
        return await scope.ServiceProvider.GetRequiredService<SignInManager<IdentityUser>>()
            .CreateUserPrincipalAsync(user!);
    }

    [Fact]
    public async Task OwnershipTransferRevokesBothSessionsAndRecoveryIsSingleUseAfterRestart()
    {
        var setup = Signup();
        string proof = "";
        var id = await setup.RequestSignupAsync(Email, (_, value) => { proof = value; return Task.CompletedTask; });
        Assert.True(await setup.CompleteSignupAsync(id!, proof, Password));
        const string invited = "member@example.test";
        ClaimsPrincipal original, member;
        string originalCode;
        await using (var app = await StartAsync())
        {
            original = await PrincipalAsync(app, Email);
            var authority = app.Services.GetRequiredService<BuiltInAuthorityTokenService>();
            ClaimsPrincipal Bearer(ClaimsPrincipal caller) => authority.ValidateToken(
                authority.IssueToken(caller.Claims, "cloudshell-control-plane", []).AccessToken)!;
            var originalBearer = Bearer(original);
            var admission = app.Services.GetRequiredService<EnvironmentAdmission>();
            Assert.True(admission.Allows(originalBearer));
            var accessor = app.Services.GetRequiredService<IHttpContextAccessor>();
            accessor.HttpContext = new DefaultHttpContext { User = original };
            await using var scope = app.Services.CreateAsyncScope();
            var manager = scope.ServiceProvider.GetRequiredService<ITenantOwnership>();
            var invitations = scope.ServiceProvider.GetRequiredService<ITenantInvitations>();
            Assert.True(manager.CanManageOwnership);
            Assert.Null(await manager.CreateRecoveryCodeAsync("wrong"));
            originalCode = (await manager.CreateRecoveryCodeAsync(Password))!;
            Assert.NotNull(originalCode);
            var code = await invitations.InviteAsync(invited, TenantAccessLevel.Reader);
            Assert.False(await manager.TransferAsync(invited, Password));
            Assert.True(await invitations.AcceptAsync(invited, code!, Password));
            Assert.True(await invitations.SetAccessAsync(invited, null));
            Assert.False(await manager.TransferAsync(invited, Password));
            Assert.True(await invitations.SetAccessAsync(invited, TenantAccessLevel.Contributor));
            member = await PrincipalAsync(app, invited);
            Assert.False(await manager.TransferAsync(invited, "wrong"));
            Assert.False(await manager.TransferAsync(Email, Password));
            Assert.True(await manager.TransferAsync(invited, Password));
            Assert.False(admission.Allows(originalBearer));
            Assert.False(admission.Allows(Bearer(member)));
            Assert.True(admission.Allows(Bearer(await PrincipalAsync(app, invited))));
            Assert.False(admission.Allows(original));
            Assert.False(admission.Allows(member));
            Assert.False(manager.CanManageOwnership);
            Assert.False(await manager.RecoverAsync(Email, originalCode, Password));
            accessor.HttpContext = null;
        }
        await using var restarted = await StartAsync();
        var policy = restarted.Services.GetRequiredService<EnvironmentAdmission>();
        Assert.False(policy.Allows(original));
        Assert.False(policy.Allows(member));
        var previous = await PrincipalAsync(restarted, Email);
        var current = await PrincipalAsync(restarted, invited);
        Assert.True(previous.IsInRole("CloudShell.Reader"));
        Assert.False(previous.IsInRole("CloudShell.TenantOwner"));
        Assert.True(current.IsInRole("CloudShell.TenantOwner"));
        Assert.True(policy.Allows(current));
        Assert.True(policy.Allows(previous));
        var http = restarted.Services.GetRequiredService<IHttpContextAccessor>();
        http.HttpContext = new DefaultHttpContext { User = previous };
        await using var readerScope = restarted.Services.CreateAsyncScope();
        Assert.False(readerScope.ServiceProvider.GetRequiredService<ITenantOwnership>().CanManageOwnership);
        http.HttpContext = new DefaultHttpContext { User = current };
        await using var ownerScope = restarted.Services.CreateAsyncScope();
        var ownership = ownerScope.ServiceProvider.GetRequiredService<ITenantOwnership>();
        var replaced = await ownership.CreateRecoveryCodeAsync(Password);
        var recovery = await ownership.CreateRecoveryCodeAsync(Password);
        Assert.NotNull(recovery);
        http.HttpContext = null;
        await using var anonymous = restarted.Services.CreateAsyncScope();
        var reset = anonymous.ServiceProvider.GetRequiredService<ITenantOwnership>();
        const string changed = "New.TestPassword.457";
        Assert.False(await reset.RecoverAsync(invited, replaced!, changed));
        Assert.False(await reset.RecoverAsync(invited, recovery, "weak"));
        Assert.True(await reset.RecoverAsync(invited, recovery, changed));
        Assert.False(await reset.RecoverAsync(invited, recovery, Password));
        Assert.False(policy.Allows(current));
        Assert.True(policy.Allows(await PrincipalAsync(restarted, invited)));
        var users = anonymous.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var owner = Assert.Single(await users.GetUsersInRoleAsync("CloudShell.TenantOwner"));
        Assert.True(await users.CheckPasswordAsync(owner, changed));
        var history = string.Join("", root.GetFiles("access-audit.jsonl", SearchOption.AllDirectories)
            .Select(file => File.ReadAllText(file.FullName)));
        Assert.Contains("transferred", history);
        Assert.Contains("recovered", history);
        Assert.False(history.Contains(recovery) || history.Contains(invited) || history.Contains(changed));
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
