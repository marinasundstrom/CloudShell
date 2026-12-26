using System.Security.Claims;

namespace CloudShell.Abstractions.Authentication;

/// <summary>Server-only recovery. Carry the challenge in protected OIDC state and supply only
/// the validated provider principal and signed authentication time.</summary>
public interface IExternalOwnerRecovery
{
    Task<string?> BeginRecoveryAsync(CancellationToken token = default);
    Task<bool> CompleteRecoveryAsync(string challenge, ClaimsPrincipal principal, long authenticatedAt,
        CancellationToken token = default);
}
