using CloudShell.Abstractions.Authentication;
using CloudShell.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Authentication;

internal sealed partial class TenantInvitations : ITenantSignInMethods
{
    private string? CurrentUser => (authorization as ClaimsCloudShellAuthorizationService)?.LocalUserId;

    private async Task<TenantLinkChallenges.Account?> LinkAccountAsync(UserManager<IdentityUser> users, IdentityUser? user)
    {
        if (links is null || founder is null || !Available || Session is null ||
            user is not { EmailConfirmed: true, SecurityStamp: { Length: > 0 } stamp } || CurrentUser != user.Id ||
            await users.IsLockedOutAsync(user) || await users.GetRolesAsync(user) is not [var role]) return null;
        if (role == OwnerRole ? !admission!.IsOwner(user.Id) :
            role is not (Reader or "CloudShell.Contributor") || admission!.ManagedMember(user.Id) is not { Suspended: false })
            return null;

        var logins = await users.GetLoginsAsync(user);
        var linked = logins.Where(l => l.LoginProvider == TenantLinkChallenges.Scheme).ToArray();
        if (linked.Length > 1 || linked is [{ ProviderDisplayName: null }]) return null;
        var primary = logins.Where(l => l.LoginProvider != TenantLinkChallenges.Scheme).ToArray();
        if (provider is null ? user.PasswordHash is null || primary.Length != 0 :
            user.PasswordHash is not null || primary is not [{ LoginProvider: TenantIdentityProvider.Scheme }]) return null;
        return new(user.Id, stamp, primary.SingleOrDefault()?.ProviderKey, linked.SingleOrDefault()?.ProviderKey,
            linked.SingleOrDefault()?.ProviderDisplayName, role);
    }

    public async Task<TenantSignInMethods?> GetMethodsAsync()
    {
        if (links is null || CurrentUser is not { } id) return null;
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        if (await LinkAccountAsync(users, await users.FindByIdAsync(id)) is not { } account) return null;
        var pending = links.Find(id, Session);
        return new(links.Additional.Authority, provider is null, account.Email,
            pending?.Account == account ? pending.Review : null);
    }

    public async Task<string?> BeginLinkAsync(bool remove, string? password)
    {
        if (links is null || CurrentUser is not { } id || Session is not { } session) return null;
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var user = await users.FindByIdAsync(id);
        if (await LinkAccountAsync(users, user) is not { } account || remove != (account.LinkedKey is not null))
            return null;
        if (provider is null && (password is not { Length: > 0 and <= 256 } ||
            !(await scope.ServiceProvider.GetRequiredService<SignInManager<IdentityUser>>()
                .CheckPasswordSignInAsync(user!, password, lockoutOnFailure: true)).Succeeded)) return null;
        return links.Start(account, session);
    }

    public void CancelLink(string id)
    {
        if (!string.IsNullOrEmpty(id)) links?.Find(CurrentUser, Session, id);
    }

    public async Task<bool> ConfirmLinkAsync(string id, CancellationToken token = default)
    {
        if (string.IsNullOrEmpty(id) || links?.Find(CurrentUser, Session, id) is not { } request) return false;
        var remove = request.Account.LinkedKey is not null;
        using var attempt = audit.Begin(authorization, remove ? "unlink-sign-in" : "link-sign-in", "tenant", token);
        var gate = admission!.MembershipChanges;
        await gate.WaitAsync(token);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var db = scope.ServiceProvider.GetRequiredService<CloudShellIdentityDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var user = await users.FindByIdAsync(request.Account.User);
            if (user is null || await LinkAccountAsync(users, user) != request.Account || Session != request.Session ||
                !links.Fresh(request)) return false;
            attempt.Subject = AccessAudit.Reference(user.Id);
            var result = remove
                ? await users.RemoveLoginAsync(user, TenantLinkChallenges.Scheme, request.Account.LinkedKey!)
                : await users.AddLoginAsync(user, request.Candidate!);
            if (!result.Succeeded || await RotateAsync(users, user, request.Account.Role) is not { } marker)
                return false;
            await transaction.CommitAsync(token);
            Admit(user.Id, marker);
            attempt.Outcome = remove ? "unlinked" : "linked";
            return true;
        }
        finally { gate.Release(); }
    }
}
