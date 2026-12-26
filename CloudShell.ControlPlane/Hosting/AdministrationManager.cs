using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.ControlPlane.Authentication;

namespace CloudShell.ControlPlane.Hosting;

internal sealed class AdministrationManager(ICloudShellAuthorizationService authorization,
    InstallationDirectory? directory = null, EnvironmentAdmission? admission = null,
    ResourceStorage? storage = null) : IAdministrationManager
{
    public Task<ControlPlaneAdministration?> GetAdministrationAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Describe());
    }

    private ControlPlaneAdministration? Describe()
    {
        if (!authorization.IsAuthenticated) return null;
        var configure = authorization.HasPermission(CloudShellPermissions.ControlPlane.Configure);
        var read = configure || authorization.HasPermission(CloudShellPermissions.ControlPlane.Read);
        var caller = authorization as ClaimsCloudShellAuthorizationService;
        var operators = caller?.CanDiscoverOperatorReview == true;
        if (!read && !operators) return null;

        return new(directory?.InstallationId, admission?.Identity.TenantId,
            admission?.Identity.EnvironmentId ?? directory?.EnvironmentId,
            read, configure, operators, storage?.Lifecycle is not null && caller?.CanAdministerLifecycle == true);
    }
}
