using System.Security.Claims;
using CloudShell.Abstractions.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.Authentication;

public sealed class ClaimsCloudShellAuthorizationService : ICloudShellAuthorizationService
{
    private readonly CloudShellAuthenticationOptions options;
    private readonly EnvironmentAdmission? admission;
    private ClaimsPrincipal User { get; }

    public ClaimsCloudShellAuthorizationService(IHttpContextAccessor httpContextAccessor,
        IOptions<CloudShellAuthenticationOptions> options, EnvironmentAdmission? admission = null)
        : this(httpContextAccessor.HttpContext?.User ?? new ClaimsPrincipal(), options.Value, admission) { }

    private ClaimsCloudShellAuthorizationService(ClaimsPrincipal user,
        CloudShellAuthenticationOptions options, EnvironmentAdmission? admission)
    {
        User = user;
        this.options = options;
        this.admission = admission;
    }

    internal OperatorAccess? Operators { get; init; }
    internal string? Subject => OperatorAccessStore.Subject(User);
    internal string? LocalSession => User.FindFirst(ExternalOwnerTransfers.SessionClaim) is
        { Issuer: ClaimsIdentity.DefaultIssuer, Value.Length: > 0 } claim ? claim.Value : null;
    internal string? LocalUserId => IsAuthenticated &&
        User.Identities.ToArray() is [ { IsAuthenticated: true } identity ] &&
        identity.FindFirst(ClaimTypes.NameIdentifier) is { Issuer: ClaimsIdentity.DefaultIssuer } claim
            ? claim.Value : null;

    internal bool CanManageOperators(string? resourceId, string? groupId)
    {
        if (Operators is not { Enabled: true } || BypassAuthorization || !IsAuthenticated || Subject is null) return false;
        var grants = Grants;
        bool Allows(string permission) => Evaluate(resourceId, groupId, permission, grants, null);
        if (resourceId is null && (string.IsNullOrWhiteSpace(groupId) || groupId == CloudShellPermissions.All ||
            string.Equals(groupId, CloudShellAuthenticationOptions.UngroupedScope, StringComparison.OrdinalIgnoreCase) ||
            !Allows(CloudShellPermissions.ResourceGroups.Read) || !Allows(CloudShellPermissions.ResourceGroups.Manage)))
            return false;
        return Allows(CloudShellPermissions.Resources.ManageAccess) &&
            Allows(CloudShellPermissions.Resources.InspectAccess) && Allows(CloudShellPermissions.Resources.Manage);
    }

    // A grant can be scoped to one resource. The review still evaluates each original target.
    internal bool CanDiscoverOperatorReview
    {
        get
        {
            if (Operators is not { Enabled: true } || BypassAuthorization || !IsAuthenticated || Subject is null)
                return false;
            string[] required = [CloudShellPermissions.Resources.ManageAccess,
                CloudShellPermissions.Resources.InspectAccess, CloudShellPermissions.Resources.Manage];
            var scoped = required.Where(permission => !HasPermission(permission)).ToArray();
            return scoped.Length == 0 || ResourcePermissionClaimAuthorization.HasPermissionsOnAnyResource(User, scoped);
        }
    }

    internal bool CanAdministerLifecycle => !BypassAuthorization && IsAuthenticated &&
        HasPermission(CloudShellPermissions.ControlPlane.Configure);

    internal bool CanReviewLegacy => Operators is { Enabled: true } && !BypassAuthorization &&
        IsAuthenticated && Subject is not null && HasPermission(CloudShellPermissions.All) &&
        HasClaim(CloudShellAuthenticationOptions.ResourceGroupClaimType, CloudShellPermissions.All, Grants);

    internal string AuditActor => BypassAuthorization ? "bypass" : AccessAudit.Identity(User);

    internal bool CanInspect(string resourceId, string? groupId)
    {
        if (BypassAuthorization || !IsAuthenticated) return false;
        var grants = Grants;
        bool Allows(string permission) => Evaluate(resourceId, groupId, permission, grants, null);
        return Allows(CloudShellPermissions.Resources.InspectAccess) &&
            (Allows(CloudShellPermissions.Resources.Read) || Allows(CloudShellPermissions.Resources.Manage));
    }

    internal ClaimsCloudShellAuthorizationService ForDirectory(ClaimsPrincipal subject) =>
        new(subject, options, admission) { RoleMappings = RoleMappings, Operators = Operators };

    // Only role mappings are reloadable. Keep authentication mode and claim
    // interpretation tied to the configured authentication pipeline.
    internal IOptionsMonitor<CloudShellAuthenticationOptions>? RoleMappings { get; init; }
    private CloudShellAuthenticationOptions Grants => RoleMappings?.CurrentValue ?? options;

    private bool BypassAuthorization =>
        !options.Enabled && !options.EvaluateClaimsWhenDisabled;

    public bool IsAuthenticated =>
        BypassAuthorization || User.Identity?.IsAuthenticated == true && (admission?.Allows(User) ?? true);

    public bool HasPermission(string permission) =>
        BypassAuthorization ||
        IsAuthenticated && HasClaim(CloudShellAuthenticationOptions.PermissionClaimType, permission, Grants);

    public bool CanAccessResourceGroup(string? resourceGroupId, string permission) =>
        Evaluate(null, resourceGroupId, permission, Grants, null);

    public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) =>
        Evaluate(resourceId, resourceGroupId, permission, Grants, null);

    internal Func<string?, string?, string, ResourcePermissionDecision> CaptureEvaluator()
    {
        var mappings = Grants;
        return (resource, group, permission) =>
        {
            var sources = new List<ResourceGrantSource>();
            var allowed = Evaluate(resource, group, permission, mappings, sources);
            return new(permission, allowed, allowed ? sources.Distinct().ToArray() : []);
        };
    }

    private bool Evaluate(string? resource, string? group, string permission,
        CloudShellAuthenticationOptions mappings, List<ResourceGrantSource>? sources)
    {
        if (BypassAuthorization)
        {
            sources?.Add(new(ResourceGrantSourceKind.AuthorizationDisabled));
            return true;
        }

        if (resource is null ? !IsAuthenticated : admission is not null && !admission.Allows(User))
            return false;

        var direct = resource is not null && HasResourcePermissionClaim(resource, permission);
        if (direct)
        {
            if (sources is null) return true;
            sources.Add(new(ResourceGrantSourceKind.ResourcePermissionClaim));
        }

        if (resource is not null && permission is CloudShellPermissions.Resources.Read or CloudShellPermissions.Resources.Actions.Lifecycle &&
            Operators is not null && IsAuthenticated && Subject is { } subject && Operators.Allows(subject, resource, group, sources))
        {
            if (sources is null) return true;
            direct = true;
        }

        var start = sources?.Count ?? 0;
        if (!HasClaim(CloudShellAuthenticationOptions.PermissionClaimType, permission, mappings, sources))
            return direct;

        var scoped = HasClaim(CloudShellAuthenticationOptions.ResourceGroupClaimType,
            group ?? CloudShellAuthenticationOptions.UngroupedScope, mappings, sources);
        if (scoped && sources is null) return true;
        if (resource is not null && !HasAnyResourcePermissionClaim())
            scoped |= HasClaim(CloudShellAuthenticationOptions.ResourceClaimType, resource, mappings, sources);

        // A permission without a matching scope contributes no grant.
        if (!scoped && sources is not null) sources.RemoveRange(start, sources.Count - start);
        return direct || scoped;
    }

    private bool HasClaim(string claimType, string value, CloudShellAuthenticationOptions mappings,
        List<ResourceGrantSource>? sources = null)
    {
        bool Matches(string grant) => grant == CloudShellPermissions.All ||
            string.Equals(grant, value, StringComparison.OrdinalIgnoreCase);
        var matched = false;
        foreach (var claim in User.Claims)
        {
            if (!string.Equals(claim.Type, claimType, StringComparison.OrdinalIgnoreCase) || !Matches(claim.Value))
                continue;
            if (sources is null) return true;
            matched = true;
            sources.Add(new(claimType switch
            {
                CloudShellAuthenticationOptions.PermissionClaimType => ResourceGrantSourceKind.PermissionClaim,
                CloudShellAuthenticationOptions.ResourceGroupClaimType => ResourceGrantSourceKind.ResourceGroupClaim,
                _ => ResourceGrantSourceKind.ResourceClaim
            }, Wildcard: claim.Value == CloudShellPermissions.All));
        }

        var grants = claimType switch
        {
            CloudShellAuthenticationOptions.PermissionClaimType => mappings.RolePermissions,
            CloudShellAuthenticationOptions.ResourceGroupClaimType => mappings.RoleResourceGroups,
            _ => null
        };
        if (grants is null) return matched;
        foreach (var role in Roles())
        {
            foreach (var grant in grants.GetValueOrDefault(role, []))
            {
                if (!Matches(grant)) continue;
                if (sources is null) return true;
                matched = true;
                sources.Add(new(claimType == CloudShellAuthenticationOptions.PermissionClaimType
                    ? ResourceGrantSourceKind.RolePermission : ResourceGrantSourceKind.RoleResourceGroup,
                    role, grant == CloudShellPermissions.All));
            }
        }
        return matched;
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
        var rolesWatch = WatchRoles(revoke);
        if (BypassAuthorization || Operators is null || Subject is not { } subject) return rolesWatch;
        var operatorsWatch = Operators.Watch(subject, revoke);
        return new OperatorAccessStore.Subscription(() =>
        {
            rolesWatch?.Dispose();
            operatorsWatch.Dispose();
        });
    }

    private IDisposable? WatchRoles(Action revoke)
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
