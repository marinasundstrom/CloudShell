namespace CloudShell.Abstractions.ControlPlane;

/// <summary>Destination-local navigation hints. Each management operation rechecks its own authority.</summary>
public sealed record ControlPlaneAdministration(
    string? InstallationId, string? TenantId, string? EnvironmentId,
    bool CanReadSettings, bool CanConfigureSettings, bool CanReviewOperators, bool CanReviewLifecycle,
    bool CanReadServiceDirectory = false, bool CanReadMembers = false, bool CanInviteMembers = false);

public sealed record DirectoryMember(string Identifier, string Source, IReadOnlyList<string> Roles,
    bool Managed = false, bool Suspended = false);

public sealed record MembershipDirectory(string? TenantId, string? EnvironmentId, IReadOnlyList<DirectoryMember> Members);

public interface IAdministrationManager
{
    Task<MembershipDirectory?> GetMembershipDirectoryAsync(CancellationToken cancellationToken = default);

    Task<ControlPlaneAdministration?> GetAdministrationAsync(CancellationToken cancellationToken = default);
}
