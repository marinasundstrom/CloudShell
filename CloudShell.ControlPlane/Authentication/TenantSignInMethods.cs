using CloudShell.Abstractions.Authentication;
using CloudShell.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Authentication;

internal sealed partial class TenantInvitations : ITenantSignInMethods
{
    private const string Migration = "provider-migration";

    private async Task ValidateMigrationsAsync(CloudShellIdentityDbContext db)
    {
        var migrated = await db.UserTokens.AsNoTracking().Where(t => t.LoginProvider == Provider && t.Name == Migration)
            .Select(t => new { t.UserId, t.Value }).ToListAsync();
        if (migrated.Count == 0) return;
        var logins = (await db.UserLogins.AsNoTracking().Select(l => new { l.UserId, l.LoginProvider, l.ProviderKey })
            .ToListAsync()).ToLookup(l => l.UserId);
        foreach (var row in migrated)
            if (links is null || provider is null ||
                logins[row.UserId].ToArray() is not [{ LoginProvider: TenantLinkChallenges.Scheme } login] ||
                row.Value != links.Binding(login.ProviderKey))
                throw new InvalidOperationException("Restore the configured identity provider and login links for migrated tenant accounts.");
    }

    // A linked login alone cannot retire the original method. Count suspended users too.
    // Only untouched invitation placeholders can enroll directly through the destination.
    private Task<int> RemainingAsync(CloudShellIdentityDbContext db, CancellationToken token) =>
        db.Users.CountAsync(user =>
            !db.UserTokens.Any(t => t.UserId == user.Id && t.LoginProvider == Provider && t.Name == Migration) &&
            (user.EmailConfirmed || user.PasswordHash != null ||
             db.UserLogins.Any(l => l.UserId == user.Id) || db.UserRoles.Any(r => r.UserId == user.Id) ||
             db.UserTokens.Any(t => t.UserId == user.Id && t.LoginProvider == Provider && t.Name == "member") ||
             !db.UserTokens.Any(t => t.UserId == user.Id && t.LoginProvider == Provider && t.Name == "invite")), token);

    public async Task<int?> RemainingMigrationsAsync(CancellationToken token = default)
    {
        if (enrollment is null || OwnerId is null) return null;
        await using var scope = scopes.CreateAsyncScope();
        var count = await RemainingAsync(scope.ServiceProvider.GetRequiredService<CloudShellIdentityDbContext>(), token);
        return OwnerId is null ? null : count;
    }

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
        if (await users.GetAuthenticationTokenAsync(user, Provider, Migration) is { } binding)
        {
            if (provider is null || user.PasswordHash is not null || primary.Length != 0 ||
                linked is not [var target] || binding != links.Binding(target.ProviderKey)) return null;
            return new(user.Id, stamp, null, target.ProviderKey, target.ProviderDisplayName, role, true);
        }
        if (provider is null ? user.PasswordHash is null || primary.Length != 0 :
            user.PasswordHash is not null || primary is not [{ LoginProvider: TenantIdentityProvider.Scheme }]) return null;
        return new(user.Id, stamp, primary.SingleOrDefault()?.ProviderKey, linked.SingleOrDefault()?.ProviderKey,
            linked.SingleOrDefault()?.ProviderDisplayName, role, false);
    }

    public async Task<TenantSignInMethods?> GetMethodsAsync()
    {
        if (links is null || CurrentUser is not { } id) return null;
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        if (await LinkAccountAsync(users, await users.FindByIdAsync(id)) is not { } account) return null;
        var pending = links.Find(id, Session);
        return new(links.Additional.Authority, provider is null, account.Email,
            pending?.Account == account ? pending.Review : null, provider?.Authority,
            links.CanMigrate && !account.Migrated, account.Migrated);
    }

    public Task<string?> BeginMigrationAsync() => BeginChangeAsync(false, null, true);

    public Task<string?> BeginLinkAsync(bool remove, string? password) => BeginChangeAsync(remove, password, false);

    private async Task<string?> BeginChangeAsync(bool remove, string? password, bool migrate)
    {
        if (links is null || CurrentUser is not { } id || Session is not { } session) return null;
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var user = await users.FindByIdAsync(id);
        if (await LinkAccountAsync(users, user) is not { Migrated: false } account ||
            (migrate ? !links.CanMigrate : remove != (account.LinkedKey is not null)))
            return null;
        if (provider is null && (password is not { Length: > 0 and <= 256 } ||
            !(await scope.ServiceProvider.GetRequiredService<SignInManager<IdentityUser>>()
                .CheckPasswordSignInAsync(user!, password, lockoutOnFailure: true)).Succeeded)) return null;
        return links.Start(account, session, migrate);
    }

    public void CancelLink(string id)
    {
        if (!string.IsNullOrEmpty(id)) links?.Find(CurrentUser, Session, id);
    }

    public async Task<bool> ConfirmLinkAsync(string id, CancellationToken token = default)
    {
        if (string.IsNullOrEmpty(id) || links?.Find(CurrentUser, Session, id) is not { } request) return false;
        var remove = request.Account.LinkedKey is not null;
        using var attempt = audit.Begin(authorization, request.Migrate ? "migrate-provider" : remove ? "unlink-sign-in" : "link-sign-in", "tenant", token);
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
            if (request.Migrate)
            {
                if (!links.CanMigrate || request.Candidate is not { } target ||
                    request.Account.PrimaryKey is not { } source ||
                    (request.Account.LinkedKey is { } existing ? existing != target.ProviderKey :
                        !(await users.AddLoginAsync(user, target)).Succeeded) ||
                    !(await users.SetAuthenticationTokenAsync(user, Provider, Migration, links.Binding(target.ProviderKey))).Succeeded ||
                    !(await users.RemoveLoginAsync(user, TenantIdentityProvider.Scheme, source)).Succeeded)
                    return false;
            }
            else
            {
                var result = remove
                    ? await users.RemoveLoginAsync(user, TenantLinkChallenges.Scheme, request.Account.LinkedKey!)
                    : await users.AddLoginAsync(user, request.Candidate!);
                if (!result.Succeeded) return false;
            }
            if (await RotateAsync(users, user, request.Account.Role) is not { } marker)
                return false;
            await transaction.CommitAsync(token);
            Admit(user.Id, marker);
            attempt.Outcome = request.Migrate ? "migrated" : remove ? "unlinked" : "linked";
            return true;
        }
        finally { gate.Release(); }
    }
}
