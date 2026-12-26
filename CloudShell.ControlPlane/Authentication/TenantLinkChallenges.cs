using CloudShell.Abstractions.Authentication;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;

namespace CloudShell.ControlPlane.Authentication;

/// <summary>Trusted host boundary for validated OIDC tickets. Pending links never issue sign-in cookies.</summary>
public sealed class TenantLinkChallenges(TenantIdentityProvider additional, TenantIdentityProvider? primary, TimeProvider clock,
    bool allowMigration = false)
{
    internal const string Scheme = "CloudShell.LinkedOidc";
    internal TenantIdentityProvider Additional => additional;
    internal bool CanMigrate => allowMigration && primary is not null;
    internal string Binding(string key) => Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new[] { additional.Authority, additional.ClientId, key })));

    internal sealed record Account(string User, string Stamp, string? PrimaryKey, string? LinkedKey, string? Email, string Role, bool Migrated);
    internal sealed record Request(Account Account, string Session, DateTimeOffset Started, bool PrimaryVerified, bool Migrate,
        UserLoginInfo? Candidate = null, TenantSignInReview? Review = null);

    private readonly Dictionary<string, Request> pending = new();
    private readonly object gate = new();

    internal UserLoginInfo? Login(ClaimsPrincipal principal)
    {
        if (additional.Login(principal) is not { } link) return null;
        var key = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] { additional.ClientId, link.ProviderKey }));
        return new(Scheme, Convert.ToHexString(key), additional.VerifiedEmail(principal));
    }

    private static TenantSignInReview Review(string email, bool remove) => new(Guid.NewGuid().ToString("N"), email, remove);
    internal bool Fresh(Request request) => clock.GetUtcNow() < request.Started.AddMinutes(5);

    internal string Start(Account account, string session, bool migrate = false)
    {
        lock (gate)
        {
            foreach (var key in pending.Where(p => p.Value.Account.User == account.User || !Fresh(p.Value))
                         .Select(p => p.Key).ToArray())
                pending.Remove(key);
            var challenge = Guid.NewGuid().ToString("N");
            pending[challenge] = new(account, session, clock.GetUtcNow(), primary is null, migrate,
                Review: primary is null && account.Email is { } email ? Review(email, true) : null);
            return challenge;
        }
    }

    private bool Timely(Request request, long authenticatedAt) => Fresh(request) &&
        authenticatedAt >= request.Started.ToUnixTimeSeconds() && authenticatedAt <= clock.GetUtcNow().ToUnixTimeSeconds() + 30;

    public bool VerifyPrimary(string challenge, ClaimsPrincipal principal, long authenticatedAt, out bool needsAdditional)
    {
        needsAdditional = false;
        lock (gate)
        {
            if (!pending.Remove(challenge, out var request) || request.PrimaryVerified || !Timely(request, authenticatedAt) ||
                primary?.Login(principal) is not { } link || link.ProviderKey != request.Account.PrimaryKey) return false;
            needsAdditional = request.Migrate || request.Account.LinkedKey is null;
            pending[challenge] = request with { PrimaryVerified = true,
                Review = needsAdditional ? null : Review(request.Account.Email!, true) };
            return true;
        }
    }

    public bool VerifyAdditional(string challenge, ClaimsPrincipal principal, long authenticatedAt)
    {
        lock (gate)
        {
            if (!pending.Remove(challenge, out var request) || !request.PrimaryVerified || request.Review is not null ||
                !Timely(request, authenticatedAt) || Login(principal) is not { ProviderDisplayName: { } email } link ||
                request.Account.LinkedKey is { } existing && (!request.Migrate || existing != link.ProviderKey)) return false;
            pending[challenge] = request with
            {
                Candidate = link,
                Review = Review(email, false) with { Migrate = request.Migrate }
            };
            return true;
        }
    }

    internal Request? Find(string? user, string? session, string? consume = null)
    {
        lock (gate)
        {
            var match = pending.FirstOrDefault(p => p.Value.Account.User == user && p.Value.Session == session);
            if (match.Value is not { Review: { } review } request || !Fresh(request)) return null;
            if (consume is null) return request;
            if (review.Id != consume) return null;
            pending.Remove(match.Key);
            return request;
        }
    }
}
