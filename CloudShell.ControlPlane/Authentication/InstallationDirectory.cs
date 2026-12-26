using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using Microsoft.Extensions.Configuration;
using System.Security.Claims;

namespace CloudShell.ControlPlane.Authentication;

internal sealed class InstallationDirectory
{
    private readonly EnvironmentAdmission? admission;
    private readonly string id;
    private readonly string environment;
    internal string InstallationId => id;
    internal string EnvironmentId => environment;
    private readonly CloudShellEnvironmentRoute[] routes;

    internal InstallationDirectory(IConfiguration config, EnvironmentAdmission? admission)
    {
        this.admission = admission;
        environment = admission?.Identity.EnvironmentId ??
            TenantMembership.RequireId(config["CloudShell:EnvironmentId"] ?? "");
        var section = config.GetSection("CloudShell:Installation");
        id = TenantMembership.RequireId(section["Id"] ?? "default");
        routes = section.GetSection("Environments").GetChildren()
            .Select(entry => new CloudShellEnvironmentRoute(TenantMembership.RequireId(entry.Key),
                CloudShellEnvironmentRoute.ValidateMount(entry.Value ?? throw new InvalidOperationException("Missing environment mount."))))
            .ToArray();
        if (routes.Length == 0) routes = [new(environment, "")];
        else if (admission is null || section["Id"] is null ||
            routes.Select(r => r.Mount).Distinct(StringComparer.OrdinalIgnoreCase).Count() != routes.Length)
            throw new InvalidOperationException("Routed discovery requires tenant membership, an installation ID and unique mounts.");
    }

    internal CloudShellInstallation? Discover(ClaimsPrincipal caller)
    {
        var actor = AccessAudit.Identity(caller);
        if (actor is "anonymous" or "unidentified") return null;
        var visible = routes.Where(r => admission is null || admission.CanEnter(caller, r.EnvironmentId)).ToArray();
        return visible.Length == 0 ? null : new(id, admission?.Identity.TenantId, actor, visible);
    }

    internal CloudShellConnectionIdentity? Identify(ClaimsPrincipal caller)
    {
        var actor = AccessAudit.Identity(caller);
        return actor is "anonymous" or "unidentified" || admission?.Allows(caller) == false
            ? null : new(id, admission?.Identity.TenantId, environment, actor);
    }
}
