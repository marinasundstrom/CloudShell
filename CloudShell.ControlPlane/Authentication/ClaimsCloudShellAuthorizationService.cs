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

    private bool BypassAuthorization =>
        !options.Enabled && !options.EvaluateClaimsWhenDisabled;

    public bool IsAuthenticated =>
        BypassAuthorization || User.Identity?.IsAuthenticated == true && (admission?.Allows(User) ?? true);

    public bool HasPermission(string permission) =>
        BypassAuthorization ||
        IsAuthenticated && HasClaim(CloudShellAuthenticationOptions.PermissionClaimType, permission);

    public bool CanAccessResourceGroup(string? resourceGroupId, string permission)
    {
        if (BypassAuthorization)
        {
            return true;
        }

        if (!HasPermission(permission))
        {
            return false;
        }

        var scope = resourceGroupId ?? CloudShellAuthenticationOptions.UngroupedScope;
        return HasClaim(CloudShellAuthenticationOptions.ResourceGroupClaimType, scope);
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

        if (!HasClaim(CloudShellAuthenticationOptions.PermissionClaimType, permission))
        {
            return false;
        }

        var groupScope = resourceGroupId ?? CloudShellAuthenticationOptions.UngroupedScope;
        if (HasClaim(CloudShellAuthenticationOptions.ResourceGroupClaimType, groupScope))
        {
            return true;
        }

        return !HasAnyResourcePermissionClaim() &&
               HasClaim(CloudShellAuthenticationOptions.ResourceClaimType, resourceId);
    }

    private bool HasClaim(string claimType, string value) =>
        User.Claims
            .Where(claim => string.Equals(claim.Type, claimType, StringComparison.OrdinalIgnoreCase))
            .Any(claim =>
                string.Equals(claim.Value, CloudShellPermissions.All, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(claim.Value, value, StringComparison.OrdinalIgnoreCase)) ||
        HasRoleGrant(claimType, value);

    private bool HasRoleGrant(string claimType, string value)
    {
        var grants = claimType switch
        {
            CloudShellAuthenticationOptions.PermissionClaimType => options.RolePermissions,
            CloudShellAuthenticationOptions.ResourceGroupClaimType => options.RoleResourceGroups,
            _ => null
        };

        if (grants is null)
        {
            return false;
        }

        var roles = User.Claims
            .Where(claim =>
                string.Equals(claim.Type, options.RoleClaimType, StringComparison.OrdinalIgnoreCase) ||
                User.Identities.Any(identity =>
                    string.Equals(identity.RoleClaimType, claim.Type, StringComparison.OrdinalIgnoreCase)))
            .Select(claim => claim.Value);

        return roles.Any(role =>
            grants.GetValueOrDefault(role, [])
                .Any(grant =>
                    string.Equals(grant, CloudShellPermissions.All, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(grant, value, StringComparison.OrdinalIgnoreCase)));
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
