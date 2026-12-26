using CloudShell.Abstractions.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace CloudShell.ControlPlane.Authentication;

// One local signup tenant per host. A restart or a new request discards any outstanding approval.
public sealed class ExternalOwnerTransfers(TenantIdentityProvider provider, TimeProvider clock)
{
    internal const string SessionClaim = "cloudshell.tenant-session";
    internal sealed record Account(string Id, string LoginKey, string Stamp);
    internal sealed record Request(string Challenge, string Session, Account Owner, Account Member,
        string Email, DateTimeOffset Created, string? ReviewId = null);

    private readonly object gate = new();
    private Request? pending;
    internal bool Fresh(Request request) => clock.GetUtcNow() < request.Created.AddMinutes(5);

    internal string Start(string session, Account owner, Account member, string email)
    {
        lock (gate)
        {
            pending = new(Guid.NewGuid().ToString("N"), session, owner, member, email, clock.GetUtcNow());
            return pending.Challenge;
        }
    }

    /// <summary>Only the host's validated OIDC callback may submit the signed subject and auth_time.</summary>
    public bool Verify(string challenge, ClaimsPrincipal principal, long authenticatedAt)
    {
        lock (gate)
        {
            if (pending is not { ReviewId: null } request || request.Challenge != challenge) return false;
            pending = null;
            if (!Fresh(request) || authenticatedAt < request.Created.ToUnixTimeSeconds() ||
                authenticatedAt > clock.GetUtcNow().ToUnixTimeSeconds() + 30 ||
                provider.Login(principal)?.ProviderKey != request.Owner.LoginKey) return false;
            pending = request with { ReviewId = Guid.NewGuid().ToString("N") };
            return true;
        }
    }

    internal Request? Find(string? session, string? owner, string? consume = null)
    {
        lock (gate)
        {
            if (pending is not { ReviewId: not null } request || request.Owner.Id != owner ||
                request.Session != session || !Fresh(request)) return null;
            if (consume is null) return request;
            if (request.ReviewId != consume) return null;
            pending = null;
            return request;
        }
    }
}

internal sealed partial class TenantInvitations
{
    private string? Session => (authorization as ClaimsCloudShellAuthorizationService)?.LocalSession;

    private static async Task<ExternalOwnerTransfers.Account?> LinkedAsync(UserManager<IdentityUser> users, IdentityUser user)
    {
        if (!user.EmailConfirmed || user.PasswordHash is not null || user.SecurityStamp is not { Length: > 0 } stamp ||
            await users.IsLockedOutAsync(user) || (await users.GetLoginsAsync(user))
                .Where(l => l.LoginProvider != TenantLinkChallenges.Scheme).ToArray() is not
                [{ LoginProvider: TenantIdentityProvider.Scheme } link]) return null;
        return new(user.Id, link.ProviderKey, stamp);
    }

    public async Task<string?> BeginAsync(string memberEmail, CancellationToken token = default)
    {
        using var attempt = audit.Begin(authorization, "begin-owner-transfer", "tenant", token);
        if (transfers is null || Session is not { } session || OwnerId is not { } id ||
            string.IsNullOrWhiteSpace(memberEmail) || memberEmail.Length > 256 || !SafeRole(Reader)) return null;

        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var owner = await users.FindByIdAsync(id);
        var member = await users.FindByEmailAsync(memberEmail.Trim());
        if (owner is null || member?.Email is null || member.Id == id ||
            admission!.ManagedMember(member.Id) is not { Suspended: false } ||
            (await users.GetRolesAsync(owner)) is not [OwnerRole] ||
            (await users.GetRolesAsync(member)) is not [Reader or "CloudShell.Contributor"] ||
            await LinkedAsync(users, owner) is not { } from || await LinkedAsync(users, member) is not { } to ||
            OwnerId != id) return null;
        attempt.Subject = AccessAudit.Reference(member.Id);
        attempt.Outcome = "challenged";
        return transfers.Start(session, from, to, member.Email);
    }

    public TenantTransferReview? Review() => transfers?.Find(Session, OwnerId) is { } request
        ? new(request.ReviewId!, request.Email) : null;

    public void Cancel(string reviewId)
    {
        if (!string.IsNullOrEmpty(reviewId)) transfers?.Find(Session, OwnerId, reviewId);
    }

    public Task<bool> ConfirmAsync(string reviewId, CancellationToken token = default) =>
        !string.IsNullOrEmpty(reviewId) && transfers?.Find(Session, OwnerId, reviewId) is { } request
            ? TransferCoreAsync(request.Email, null, request, token) : Task.FromResult(false);
}
