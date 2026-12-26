namespace CloudShell.Abstractions.ControlPlane;

/// <summary>A service destination never identifies a tenant by environment name alone.</summary>
public sealed record ServiceTenantScope(string InstallationId, string TenantId, string EnvironmentId);
public sealed record ServiceTenantReport(ServiceTenantScope Scope, MembershipDirectory Directory,
    AdministrationUsage? Usage, bool? InvitationsPaused);
public sealed record ServiceTenantTarget(string Id, ServiceTenantScope Scope);
public sealed record ServiceTenantCatalog(IReadOnlyList<ServiceTenantTarget> Targets, bool Incomplete);

/// <summary>Caller-bound service operations only. No workspace or resource connection is exposed.</summary>
public interface IServiceAdministration
{
    bool CanBrowse { get; }
    Task<ServiceTenantCatalog> ListAsync(CancellationToken token = default);
    Task<ServiceTenantReport?> InspectAsync(string id, CancellationToken token = default);
    Task<bool> SetInvitationsPausedAsync(string id, bool paused, CancellationToken token = default);
}
