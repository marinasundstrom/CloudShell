using System.Security.Claims;

namespace CloudShell.Abstractions.Authentication;

/// <summary>Server-only boundary. Supply the validated provider principal, never form or API claims.</summary>
public interface IExternalTenantMembership
{
    const string ProofScheme = "CloudShell.TenantProof";
    string EnrollmentProofScheme => ProofScheme;
    bool UsesLinkedEnrollment => false;
    bool OriginalRetired => false;
    string? EnrollmentAuthority => null;
    Task<int?> RemainingMigrationsAsync(CancellationToken token = default) => Task.FromResult<int?>(null);
    string? VerifiedEmail(ClaimsPrincipal principal);
    Task<bool> AcceptExternalAsync(ClaimsPrincipal principal, string code, CancellationToken token = default);
}
