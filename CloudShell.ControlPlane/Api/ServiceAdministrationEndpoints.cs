using CloudShell.Abstractions.Authentication;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace CloudShell.ControlPlane.Api;

internal static class ServiceAdministrationEndpoints
{
    internal static void MapServiceAdministration(this RouteGroupBuilder api)
    {
        var service = api.MapGroup("/administration/service");
        // The parent group validates the actor and full context. Never accept a cookie fallback.
        service.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "private, no-store";
            if (!ReferenceEquals(http.User, http.Items[BuiltInAuthorityEndpointExtensions.ValidatedBearer]) ||
                !http.Request.Headers.ContainsKey(CloudShellConnectionIdentity.Header))
                return Results.StatusCode(403);
            return await next(context);
        });

        service.MapGet("", InspectAsync).WithName("CloudShell_GetServiceTenant")
            .Produces<ServiceTenantReport>().Produces(403).Produces(404);
        service.MapPut("/enrollment", SetEnrollmentAsync).WithName("CloudShell_SetServiceTenantEnrollment")
            .Produces(204).Produces(403).Produces(404);
    }

    private static async Task<IResult> InspectAsync([FromServices] IAdministrationManager manager,
        [FromServices] ITenantInvitations invitations, [FromServices] ICloudShellAuthorizationService authorization,
        CancellationToken token)
    {
        if (await manager.GetAdministrationAsync(token) is not
            { CanReadServiceDirectory: true, InstallationId: { } installation, TenantId: { } tenant, EnvironmentId: { } environment } access ||
            await manager.GetMembershipDirectoryAsync(token) is not { } members)
            return Results.NotFound();
        var usage = access.CanReadUsage ? await manager.GetAdministrationUsageAsync(token) : null;
        var paused = authorization.HasPermission(CloudShellPermissions.Administration.ManageTenants)
            ? invitations.InvitationsPaused : null;
        if (!authorization.HasPermission(CloudShellPermissions.Administration.ReadServiceDirectory))
            return Results.NotFound();
        return Results.Ok(new ServiceTenantReport(new(installation, tenant, environment), members, usage, paused));
    }

    private static async Task<IResult> SetEnrollmentAsync([FromBody] bool paused,
        [FromServices] ITenantInvitations invitations, [FromServices] IAdministrationManager manager, CancellationToken token)
    {
        if (await manager.GetAdministrationAsync(token) is not { CanReadServiceDirectory: true, TenantId: not null } ||
            !await invitations.SetInvitationsPausedAsync(paused, token))
            return Results.NotFound();
        return Results.NoContent();
    }
}
