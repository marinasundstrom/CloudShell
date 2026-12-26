namespace CloudShell.Abstractions.Authorization;

/// <summary>A point-in-time explanation of resource access, never an authorization credential.</summary>
public sealed record ResourceEffectiveAccess(
    string ResourceId,
    string? ResourceGroupId,
    ResourceAccessLevel AccessLevel,
    IReadOnlyList<ResourcePermissionDecision> ResourcePermissions,
    IReadOnlyList<ResourcePermissionDecision> GroupPermissions)
{
    public bool CanInspectPrincipals { get; init; }
    public bool CanManageOperators { get; init; }
    public bool CanManageGroupOperators { get; init; }
    public bool IsDirectorySnapshot { get; init; }
}

public sealed record OperatorAccessChange(bool Granted, bool Changed);

public sealed record ResourcePermissionDecision(
    string Permission,
    bool Allowed,
    IReadOnlyList<ResourceGrantSource> Sources);

/// <summary>Only matched role names may be included. Claim contents stay at the destination.</summary>
public sealed record ResourceGrantSource(ResourceGrantSourceKind Kind, string? Role = null, bool Wildcard = false);

public enum ResourceGrantSourceKind
{
    Policy,
    AuthorizationDisabled,
    ResourcePermissionClaim,
    PermissionClaim,
    ResourceGroupClaim,
    ResourceClaim,
    RolePermission,
    RoleResourceGroup,
    ManagePermission,
    OperatorAssignment,
    GroupOperatorAssignment
}
