using CloudShell.Abstractions.Authentication;
using CloudShell.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;
using System.Text.Json;

namespace CloudShell.ControlPlane.Authentication;

internal sealed partial class TenantInvitations : IExternalOwnerRecovery
{
    // Bind protected state to this installation and owner generation. Parallel attempts
    // need no pending server records and the first success invalidates all of them.
    private string RecoveryChallenge(ExternalOwnerTransfers.Account account, long started) =>
        account.Challenge($"{started}.{Convert.ToHexString(Digest(JsonSerializer.Serialize(new
        {
            Provider, provider!.Authority, provider.ClientId, account, started
        })))}");

    public async Task<string?> BeginRecoveryAsync(CancellationToken token = default)
    {
        if (provider is null || founder is null || !Available) return null;
        token.ThrowIfCancellationRequested();
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        if (await users.GetUsersInRoleAsync(OwnerRole) is not [var owner] || !admission!.IsOwner(owner.Id) ||
            await LinkedAsync(users, owner) is not { } link) return null;
        return RecoveryChallenge(link, scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().ToUnixTimeSeconds());
    }

    public async Task<bool> CompleteRecoveryAsync(string challenge, ClaimsPrincipal principal, long authenticatedAt,
        CancellationToken token = default)
    {
        using var attempt = audit.Begin(authorization, "recover-external-tenant-owner", "tenant", token);
        if (founder is null || !Available || provider is null || challenge is not { Length: <= 90 }) return false;
        var migrated = ExternalOwnerTransfers.SchemeFor(challenge) == TenantLinkChallenges.Scheme;
        var value = migrated ? challenge["linked:".Length..] : challenge;
        if ((migrated ? links?.Login(principal) : provider.Login(principal)) is not { } login ||
            value.Split('.') is not [var timestamp, _] || !long.TryParse(timestamp, out var started)) return false;
        var gate = admission!.MembershipChanges;
        await gate.WaitAsync(token);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().ToUnixTimeSeconds();
            if (started <= now - 600 || started > now || authenticatedAt < started || authenticatedAt > now + 30)
                return false;
            var users = services.GetRequiredService<UserManager<IdentityUser>>();
            var db = services.GetRequiredService<CloudShellIdentityDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var owner = await users.FindByLoginAsync(login.LoginProvider, login.ProviderKey);
            if (owner is null || !admission.IsOwner(owner.Id) || await users.GetRolesAsync(owner) is not [OwnerRole] ||
                await LinkedAsync(users, owner) is not { } link || link.LoginKey != login.ProviderKey ||
                RecoveryChallenge(link, started) != challenge)
                return false;

            attempt.Subject = AccessAudit.Reference(owner.Id);
            var updated = await RotateAsync(users, owner, OwnerRole);
            if (updated is null) return false;
            await transaction.CommitAsync(token);
            Admit(owner.Id, updated);
            attempt.Outcome = "recovered";
            return true;
        }
        finally { gate.Release(); }
    }
}
