using System.Security.Claims;
using CloudShell.Abstractions.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace CloudShell.Hosting.Authentication;

internal sealed class UiHostRoleOptions
{
    public Dictionary<string, string[]> RolePermissions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

// Only used when the host has not installed its own policy or a combined Control Plane.
internal sealed class UiHostAuthorizationService(IHttpContextAccessor accessor,
    IOptionsMonitor<UiHostRoleOptions> roles, string roleType, bool bypass) : ICloudShellAuthorizationService
{
    private readonly ClaimsPrincipal? user = accessor.HttpContext?.User;

    public bool IsAuthenticated => bypass || user?.Identity?.IsAuthenticated == true;

    public bool HasPermission(string permission)
    {
        var service = permission is CloudShellPermissions.Administration.ReadServiceDirectory or
            CloudShellPermissions.Administration.ManageTenants or CloudShellPermissions.Administration.ReadUsage;
        if (bypass) return !service;
        if (IsDestinationHint(permission)) return true;
        if (!IsAuthenticated || !service && permission is not (CloudShellPermissions.Shell.Configure or CloudShellPermissions.Shell.Read))
            return false;

        bool Matches(string value) => value == CloudShellPermissions.All ||
            string.Equals(value, permission, StringComparison.OrdinalIgnoreCase);
        var mappings = roles.CurrentValue.RolePermissions;
        foreach (var identity in user!.Identities.Where(i => i.IsAuthenticated))
        {
            foreach (var claim in identity.Claims)
            {
                if (claim.Type == CloudShellAuthorizationClaimTypes.Permission && Matches(claim.Value)) return true;
                if (claim.Type != identity.RoleClaimType && claim.Type != roleType) continue;
                if (mappings.TryGetValue(claim.Value, out var grants))
                {
                    if (grants.Any(Matches)) return true;
                    continue;
                }
                if (claim.Value == "CloudShell.Administrator") return true;
                if (service)
                {
                    if (claim.Value == "CloudShell.ServiceAdministrator") return true;
                    continue;
                }
                if (claim.Value == "CloudShell.ShellAdministrator") return true;
                if (permission == CloudShellPermissions.Shell.Read &&
                    claim.Value is "CloudShell.Reader" or "CloudShell.Contributor") return true;
            }
        }
        return false;
    }

    // Remote resource UI hints stay optimistic until the destination supplies its
    // capabilities. These hints never authorize local administration.
    private static bool IsDestinationHint(string permission) => permission is
        CloudShellPermissions.Resources.Read or CloudShellPermissions.Resources.ReadRuntimeManaged or
        CloudShellPermissions.Resources.Create or CloudShellPermissions.Resources.Manage or
        CloudShellPermissions.Resources.Reference or CloudShellPermissions.ResourceGroups.Read or
        CloudShellPermissions.ResourceGroups.Create or CloudShellPermissions.ResourceGroups.Manage or
        CloudShellPermissions.Observability.Read or CloudShellPermissions.Usage.Read;

    public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => bypass || IsDestinationHint(permission);

    public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) =>
        bypass || IsDestinationHint(permission) || permission.EndsWith("/action", StringComparison.OrdinalIgnoreCase);
}
