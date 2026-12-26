using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Authentication;

internal static class ResourceAccessReport
{
    public static ResourceEffectiveAccess? Create(ICloudShellAuthorizationService authorization,
        Resource resource, string? groupId)
    {
        var explain = (authorization as ClaimsCloudShellAuthorizationService)?.CaptureEvaluator();
        ResourcePermissionDecision Check(string? id, string permission)
        {
            if (explain is not null) return explain(id, groupId, permission);
            var allowed = id is null
                ? authorization.CanAccessResourceGroup(groupId, permission)
                : authorization.CanAccessResource(id, groupId, permission);
            return new(permission, allowed, allowed ? [new(ResourceGrantSourceKind.Policy)] : []);
        }

        var manage = Check(resource.Id, CloudShellPermissions.Resources.Manage);
        ResourcePermissionDecision WithManage(string permission)
        {
            var decision = Check(resource.Id, permission);
            return manage.Allowed && !decision.Allowed
                ? new(permission, true, [new(ResourceGrantSourceKind.ManagePermission)])
                : decision;
        }

        var read = WithManage(CloudShellPermissions.Resources.Read);
        var operations = resource.ResourceActions.Select(ResourceActionPermissions.GetRequiredPermission)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(WithManage).ToArray();
        var level = manage.Allowed ? ResourceAccessLevel.Manage :
            operations.Any(operation => operation.Allowed) ? ResourceAccessLevel.Operate :
            read.Allowed ? ResourceAccessLevel.Read : ResourceAccessLevel.None;
        if (!level.AllowsRead()) return null;

        var groupRead = groupId is null ? null : Check(null, CloudShellPermissions.ResourceGroups.Read);
        var visible = groupRead?.Allowed == true;
        return new(resource.Id, visible ? groupId : null, level,
            [read, manage, ..operations],
            visible ? [groupRead!, Check(null, CloudShellPermissions.ResourceGroups.Manage),
                Check(null, CloudShellPermissions.Resources.Create)] : []);
    }
}
