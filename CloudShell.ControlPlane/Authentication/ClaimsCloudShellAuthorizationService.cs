using System.Security.Claims;
using CloudShell.Abstractions.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.Authentication;

public sealed class ClaimsCloudShellAuthorizationService(
    IHttpContextAccessor httpContextAccessor,
    IOptions<CloudShellAuthenticationOptions> options,
    EnvironmentAdmission? admission = null) : ICloudShellAuthorizationService
{
    private readonly CloudShellAuthenticationOptions options = options.Value;
    private readonly ClaimsPrincipal user =
        httpContextAccessor.HttpContext?.User ?? new ClaimsPrincipal();

    private ClaimsPrincipal User => user;

    // Only role mappings are reloadable. Keep authentication mode and claim
    // interpretation tied to the configured authentication pipeline.
    internal IOptionsMonitor<CloudShellAuthenticationOptions>? RoleMappings { get; init; }
    private CloudShellAuthenticationOptions Grants => RoleMappings?.CurrentValue ?? options;

    private bool BypassAuthorization =>
        !options.Enabled && !options.EvaluateClaimsWhenDisabled;

    public bool IsAuthenticated =>
        BypassAuthorization || User.Identity?.IsAuthenticated == true && (admission?.Allows(User) ?? true);

    public bool HasPermission(string permission) => HasPermission(permission, Grants);

    private bool HasPermission(string permission, CloudShellAuthenticationOptions grants) =>
        BypassAuthorization ||
        IsAuthenticated && HasClaim(CloudShellAuthenticationOptions.PermissionClaimType, permission, grants);

    public bool CanAccessResourceGroup(string? resourceGroupId, string permission)
    {
        if (BypassAuthorization)
        {
            return true;
        }

        var grants = Grants;
        if (!HasPermission(permission, grants))
        {
            return false;
        }

        var scope = resourceGroupId ?? CloudShellAuthenticationOptions.UngroupedScope;
        return HasClaim(CloudShellAuthenticationOptions.ResourceGroupClaimType, scope, grants);
    }

    public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission)
    {
        if (BypassAuthorization)
        {
            return true;
        }

        if (admission is not null && !admission.Allows(User))
            return false;

        if (HasResourcePermissionClaim(resourceId, permission))
        {
            return true;
        }

        var grants = Grants;
        if (!HasClaim(CloudShellAuthenticationOptions.PermissionClaimType, permission, grants))
        {
            return false;
        }

        var groupScope = resourceGroupId ?? CloudShellAuthenticationOptions.UngroupedScope;
        if (HasClaim(CloudShellAuthenticationOptions.ResourceGroupClaimType, groupScope, grants))
        {
            return true;
        }

        return !HasAnyResourcePermissionClaim() &&
               HasClaim(CloudShellAuthenticationOptions.ResourceClaimType, resourceId, grants);
    }

    private bool HasClaim(string claimType, string value, CloudShellAuthenticationOptions grants) =>
        User.Claims
            .Where(claim => string.Equals(claim.Type, claimType, StringComparison.OrdinalIgnoreCase))
            .Any(claim =>
                string.Equals(claim.Value, CloudShellPermissions.All, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(claim.Value, value, StringComparison.OrdinalIgnoreCase)) ||
        HasRoleGrant(claimType, value, grants);

    private bool HasRoleGrant(string claimType, string value, CloudShellAuthenticationOptions mappings)
    {
        var grants = claimType switch
        {
            CloudShellAuthenticationOptions.PermissionClaimType => mappings.RolePermissions,
            CloudShellAuthenticationOptions.ResourceGroupClaimType => mappings.RoleResourceGroups,
            _ => null
        };

        if (grants is null)
        {
            return false;
        }

        return Roles().Any(role =>
            grants.GetValueOrDefault(role, [])
                .Any(grant =>
                    string.Equals(grant, CloudShellPermissions.All, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(grant, value, StringComparison.OrdinalIgnoreCase)));
    }

    private IEnumerable<string> Roles() =>
        User.Claims
            .Where(claim =>
                string.Equals(claim.Type, options.RoleClaimType, StringComparison.OrdinalIgnoreCase) ||
                User.Identities.Any(identity =>
                    string.Equals(identity.RoleClaimType, claim.Type, StringComparison.OrdinalIgnoreCase)))
            .Select(claim => claim.Value);

    internal IDisposable? WatchGrantChanges(Action revoke)
    {
        if (RoleMappings is null || BypassAuthorization) return null;
        var roles = Roles().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (roles.Length == 0) return null;

        HashSet<string> Collect(Dictionary<string, string[]> grants) =>
            roles.SelectMany(role => grants.GetValueOrDefault(role, []))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var initial = Grants;
        var permissions = Collect(initial.RolePermissions);
        var groups = Collect(initial.RoleResourceGroups);
        void Check(CloudShellAuthenticationOptions next)
        {
            if (!permissions.SetEquals(Collect(next.RolePermissions)) ||
                !groups.SetEquals(Collect(next.RoleResourceGroups))) revoke();
        }

        var subscription = RoleMappings.OnChange((next, name) =>
        {
            if (name == Options.DefaultName) Check(next);
        });
        Check(Grants); // Close the gap between capturing the grants and subscribing.
        return subscription;
    }

    private bool HasAnyResourcePermissionClaim() =>
        User.Claims.Any(claim =>
            string.Equals(
                claim.Type,
                CloudShellAuthenticationOptions.ResourcePermissionClaimType,
                StringComparison.OrdinalIgnoreCase));

    private bool HasResourcePermissionClaim(string resourceId, string permission) =>
        ResourcePermissionClaimAuthorization.HasResourcePermission(
            User,
            resourceId,
            permission);
}
