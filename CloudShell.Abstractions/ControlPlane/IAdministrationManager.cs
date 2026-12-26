namespace CloudShell.Abstractions.ControlPlane;

/// <summary>Destination-local navigation hints. Each management operation rechecks its own authority.</summary>
public sealed record ControlPlaneAdministration(
    string? InstallationId, string? TenantId, string? EnvironmentId,
    bool CanReadSettings, bool CanConfigureSettings, bool CanReviewOperators, bool CanReviewLifecycle,
    bool CanReadServiceDirectory = false, bool CanReadMembers = false, bool CanInviteMembers = false,
    bool CanReadUsage = false);

public sealed record DirectoryMember(string Identifier, string Source, IReadOnlyList<string> Roles,
    bool Managed = false, bool Suspended = false);

public sealed record MembershipDirectory(string? TenantId, string? EnvironmentId, IReadOnlyList<DirectoryMember> Members);

public sealed record AdministrationUsage(string? TenantId, string? EnvironmentId, DateTimeOffset From,
    DateTimeOffset To, int ReportingResources, IReadOnlyList<UsageMeasurement> Measurements);

public sealed record UsageMeasurement(string Name, string? Unit, int Samples, double Average, double Peak);

public interface IAdministrationManager
{
    Task<AdministrationUsage?> GetAdministrationUsageAsync(CancellationToken cancellationToken = default);

    Task<MembershipDirectory?> GetMembershipDirectoryAsync(CancellationToken cancellationToken = default);

    Task<ControlPlaneAdministration?> GetAdministrationAsync(CancellationToken cancellationToken = default);
}
