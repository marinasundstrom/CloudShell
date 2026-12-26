using System.Security.Claims;

namespace CloudShell.Abstractions.Authentication;

/// <summary>Server-only boundary. Supply the validated provider principal, never form or API claims.</summary>
public interface IExternalTenantMembership
{
    const string ProofScheme = "CloudShell.TenantProof";
    string? VerifiedEmail(ClaimsPrincipal principal);
    Task<bool> AcceptExternalAsync(ClaimsPrincipal principal, string code, CancellationToken token = default);
}
