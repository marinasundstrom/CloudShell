namespace CloudShell.Abstractions.ControlPlane;

/// <summary>Destination-local navigation hints. Each management operation rechecks its own authority.</summary>
public sealed record ControlPlaneAdministration(
    string? InstallationId, string? TenantId, string? EnvironmentId,
    bool CanReadSettings, bool CanConfigureSettings, bool CanReviewOperators, bool CanReviewLifecycle);

public interface IAdministrationManager
{
    Task<ControlPlaneAdministration?> GetAdministrationAsync(CancellationToken cancellationToken = default);
}
