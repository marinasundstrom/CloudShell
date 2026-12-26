using CloudShell.Abstractions.Authentication;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.Hosting.Shell;

internal sealed record AdministrationWorkspace(ControlPlaneAdministration? Destination, bool Support,
    bool Invitations, bool Unavailable)
{
    internal bool ManageTenant { get; init; }
    internal bool ManageMembers { get; init; }
    internal bool HasCatalog { get; init; }
    internal bool Service => HasCatalog || Destination?.CanReadServiceDirectory == true || Support;
    internal bool Tenant => Destination is { TenantId: not null, CanReadMembers: true };

    internal static async Task<AdministrationWorkspace> LoadAsync(IServiceProvider services, CancellationToken token)
    {
        var authorization = services.GetRequiredService<ICloudShellAuthorizationService>();
        var catalog = services.GetService<IServiceAdministration>()?.CanBrowse == true;
        var local = services.GetService<ICloudShellEnvironmentBinding>() is null;
        var support = local && authorization.IsAuthenticated &&
            authorization.HasPermission(CloudShellPermissions.Identity.InspectUsers) &&
            services.GetService<IAccountService>()?.SupportsLocalUserAdministration == true;
        try
        {
            var destination = services.GetService<IAdministrationManager>() is { } manager
                ? await manager.GetAdministrationAsync(token) : null;
            var invite = local && destination?.CanInviteMembers == true && services.GetService<ITenantInvitations>() is not null;
            return new(destination, support, invite, false)
            {
                HasCatalog = catalog,
                ManageTenant = local && destination is { TenantId: not null, CanReadServiceDirectory: true } &&
                    authorization.HasPermission(CloudShellPermissions.Administration.ManageTenants) &&
                    services.GetService<IAccountService>()?.LocalUserStoreKind == CloudShellLocalUserStoreKind.Persistent &&
                    services.GetService<ITenantInvitations>() is not null,
                ManageMembers = local && authorization.IsAuthenticated && destination?.CanReadMembers == true &&
                    authorization.HasPermission(CloudShellPermissions.Administration.ManageMembers) &&
                    services.GetService<ITenantInvitations>() is not null
            };
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // Account support belongs to the UI host. Never switch destinations on failure.
            return new(null, support, false, true) { HasCatalog = catalog };
        }
    }
}
