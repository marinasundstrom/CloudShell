using CloudShell.Abstractions.Authorization;
using CloudShell.ControlPlane.Hosting;
using CloudShell.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Cryptography;

namespace CloudShell.ControlPlane.Authentication;

internal sealed record SignupFounder(string Id);

internal sealed partial class TenantInvitations
{
    private const string OwnerRole = CloudShellInstallationSetup.OwnerRole;
    private const string Reader = "CloudShell.Reader";
    private const string Recovery = "owner-recovery";
    private string? OwnerId => founder is not null && Available &&
        authorization is ClaimsCloudShellAuthorizationService { LocalUserId: { } id } &&
        admission!.IsOwner(id) && authorization.HasPermission(CloudShellPermissions.Administration.ManageMembers)
            ? id : null;

    public bool CanManageOwnership => OwnerId is not null;

    private async Task<IdentityUser?> VerifyOwnerAsync(IServiceProvider services, string password)
    {
        if (provider is not null || OwnerId is not { } id || string.IsNullOrEmpty(password) || password.Length > 256) return null;
        var users = services.GetRequiredService<UserManager<IdentityUser>>();
        var owner = await users.FindByIdAsync(id);
        if (owner is not { EmailConfirmed: true } || (await users.GetRolesAsync(owner)) is not [OwnerRole])
            return null;
        var signIn = services.GetRequiredService<SignInManager<IdentityUser>>();
        return (await signIn.CheckPasswordSignInAsync(owner, password, lockoutOnFailure: true)).Succeeded ? owner : null;
    }

    public Task<bool> TransferAsync(string memberEmail, string currentPassword, CancellationToken token = default) =>
        provider is null ? TransferCoreAsync(memberEmail, currentPassword, null, token) : Task.FromResult(false);

    private async Task<bool> TransferCoreAsync(string memberEmail, string? password,
        ExternalOwnerTransfers.Request? request, CancellationToken token)
    {
        using var attempt = audit.Begin(authorization, "transfer-tenant-ownership", "tenant", token);
        if (!CanManageOwnership || string.IsNullOrWhiteSpace(memberEmail) || !SafeRole(Reader)) return false;
        var gate = admission!.MembershipChanges;
        await gate.WaitAsync(token);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var users = services.GetRequiredService<UserManager<IdentityUser>>();
            var owner = request is null ? await VerifyOwnerAsync(services, password!) :
                await users.FindByIdAsync(request.Owner.Id);
            if (owner is null || OwnerId != owner.Id) return false;
            var db = services.GetRequiredService<CloudShellIdentityDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var member = await users.FindByEmailAsync(memberEmail.Trim());
            if (member is not { EmailConfirmed: true } || member.Id == owner.Id ||
                admission.ManagedMember(member.Id) is not { Suspended: false } || await users.IsLockedOutAsync(member) ||
                (await users.GetRolesAsync(member)) is not [var role] || role is not (Reader or "CloudShell.Contributor") ||
                (await users.GetAuthenticationTokenAsync(member, Provider, "member"))?.Split('|')[0] != role)
                return false;
            if (request is null ? member.PasswordHash is null :
                transfers is null || !transfers.Fresh(request) || Session != request.Session ||
                (await users.GetRolesAsync(owner)) is not [OwnerRole] ||
                await LinkedAsync(users, owner) != request.Owner || await LinkedAsync(users, member) != request.Member)
                return false;
            attempt.Subject = AccessAudit.Reference(member.Id);
            if (!(await users.RemoveFromRoleAsync(owner, OwnerRole)).Succeeded ||
                !(await users.AddToRoleAsync(owner, Reader)).Succeeded ||
                !(await users.RemoveFromRoleAsync(member, role)).Succeeded ||
                !(await users.AddToRoleAsync(member, OwnerRole)).Succeeded ||
                !(await users.RemoveAuthenticationTokenAsync(owner, Provider, Recovery)).Succeeded) return false;
            if (!(await users.GetClaimsAsync(owner)).Any(c => c.Type == CloudShellAuthorizationClaimTypes.ResourceGroup) &&
                !(await users.AddClaimAsync(owner, new(CloudShellAuthorizationClaimTypes.ResourceGroup, CloudShellPermissions.All))).Succeeded)
                return false;
            var previous = await RotateAsync(users, owner, Reader);
            var next = await RotateAsync(users, member, OwnerRole);
            if (previous is null || next is null || OwnerId != owner.Id || !SafeRole(Reader)) return false;
            await transaction.CommitAsync(token);
            Admit(owner.Id, previous);
            Admit(member.Id, next);
            attempt.Outcome = "transferred";
            return true;
        }
        finally { gate.Release(); }
    }

    public async Task<string?> CreateRecoveryCodeAsync(string currentPassword, CancellationToken token = default)
    {
        using var attempt = audit.Begin(authorization, "issue-owner-recovery", "tenant", token);
        if (!CanManageOwnership) return null;
        var gate = admission!.MembershipChanges;
        await gate.WaitAsync(token);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var owner = await VerifyOwnerAsync(scope.ServiceProvider, currentPassword);
            if (owner is null || OwnerId != owner.Id) return null;
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var digest = Digest($"{owner.SecurityStamp}/{code}");
            if (!(await users.SetAuthenticationTokenAsync(owner, Provider, Recovery, Convert.ToHexString(digest))).Succeeded)
                return null;
            attempt.Outcome = "issued";
            return code;
        }
        finally { gate.Release(); }
    }

    public async Task<bool> RecoverAsync(string email, string code, string newPassword, CancellationToken token = default)
    {
        using var attempt = audit.Begin(authorization, "recover-tenant-owner", "tenant", token);
        if (provider is not null || founder is null || !Available || string.IsNullOrWhiteSpace(email) || email.Length > 256 ||
            code is not { Length: 64 } || newPassword is not { Length: >= 12 and <= 256 }) return false;
        var gate = admission!.MembershipChanges;
        await gate.WaitAsync(token);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var db = scope.ServiceProvider.GetRequiredService<CloudShellIdentityDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var owner = await users.FindByEmailAsync(email.Trim());
            if (owner is not { EmailConfirmed: true } || !admission.IsOwner(owner.Id) ||
                (await users.GetRolesAsync(owner)) is not [OwnerRole] ||
                await users.GetAuthenticationTokenAsync(owner, Provider, Recovery) is not { } digest ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(digest), Digest($"{owner.SecurityStamp}/{code}")))
                return false;
            attempt.Subject = AccessAudit.Reference(owner.Id);
            var reset = await users.GeneratePasswordResetTokenAsync(owner);
            if (!(await users.ResetPasswordAsync(owner, reset, newPassword)).Succeeded ||
                !(await users.RemoveAuthenticationTokenAsync(owner, Provider, Recovery)).Succeeded ||
                !(await users.SetLockoutEndDateAsync(owner, null)).Succeeded ||
                !(await users.ResetAccessFailedCountAsync(owner)).Succeeded) return false;
            var updated = await RotateAsync(users, owner, OwnerRole);
            if (updated is null) return false;
            await transaction.CommitAsync(token);
            Admit(owner.Id, updated);
            attempt.Outcome = "recovered";
            return true;
        }
        finally { gate.Release(); }
    }

    private async Task<string?> RotateAsync(UserManager<IdentityUser> users, IdentityUser user, string role)
    {
        var version = Guid.NewGuid().ToString("N");
        foreach (var claim in (await users.GetClaimsAsync(user)).Where(c => c.Type == EnvironmentAdmission.VersionClaim))
            if (!(await users.RemoveClaimAsync(user, claim)).Succeeded) return null;
        var marker = $"{role}|{version}";
        if (!(await users.AddClaimAsync(user, new(EnvironmentAdmission.VersionClaim, version))).Succeeded ||
            !(await users.SetAuthenticationTokenAsync(user, Provider, "member", marker)).Succeeded ||
            !(await users.UpdateSecurityStampAsync(user)).Succeeded) return null;
        return marker;
    }
}
