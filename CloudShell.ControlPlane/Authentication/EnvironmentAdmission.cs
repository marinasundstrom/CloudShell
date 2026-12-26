using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Authorization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace CloudShell.ControlPlane.Authentication;

/// <summary>Destination-local policy shared by management endpoints and in-process permission checks.</summary>
public sealed class EnvironmentAdmission(TenantMembership membership, string environmentId)
{
    public ControlPlaneEnvironmentIdentity Identity { get; } =
        new(membership.TenantId, TenantMembership.RequireId(environmentId));

    internal bool CanEnter(ClaimsPrincipal caller, string id) => membership.CanEnter(caller, id);

    public bool Allows(ClaimsPrincipal caller) => membership.CanEnter(caller, Identity.EnvironmentId);

    internal static void Register(IServiceCollection services, IConfiguration configuration,
        CloudShellAuthenticationOptions authentication)
    {
        var section = configuration.GetSection("CloudShell:EnvironmentAccess");
        if (!section.Exists())
        {
            if (configuration.GetSection("CloudShell:Installation").Exists())
            {
                if (!authentication.Enabled)
                    throw new InvalidOperationException("Installation discovery requires authentication.");
                services.AddSingleton(new InstallationDirectory(configuration, null));
                ConfigureApiRedirects(services);
            }
            return;
        }

        if (!authentication.Enabled)
            throw new InvalidOperationException("Environment access requires authentication.");
        if (authentication.ServiceBearer.Enabled &&
            (string.IsNullOrWhiteSpace(authentication.ServiceBearer.Issuer) ||
             string.IsNullOrWhiteSpace(authentication.ServiceBearer.Audience)))
            throw new InvalidOperationException("Environment access requires a service bearer issuer and audience.");

        var options = section.Get<TenantMembershipOptions>() ?? throw new InvalidOperationException("Missing tenant membership.");
        var admission = new EnvironmentAdmission(new TenantMembership(options), section["EnvironmentId"] ?? "");
        services.AddSingleton(admission);
        services.AddSingleton(new InstallationDirectory(configuration, admission));

        ConfigureApiRedirects(services);
    }

    private static void ConfigureApiRedirects(IServiceCollection services)
    {
        // A remote management client cannot follow an interactive login or access-denied redirect.
        services.PostConfigureAll<CookieAuthenticationOptions>(cookie =>
        {
            var login = cookie.Events.OnRedirectToLogin;
            var denied = cookie.Events.OnRedirectToAccessDenied;
            cookie.Events.OnRedirectToLogin = context => IsManagementApi(context.HttpContext)
                ? Results.StatusCode(StatusCodes.Status401Unauthorized).ExecuteAsync(context.HttpContext)
                : login(context);
            cookie.Events.OnRedirectToAccessDenied = context => IsManagementApi(context.HttpContext)
                ? Results.StatusCode(StatusCodes.Status403Forbidden).ExecuteAsync(context.HttpContext)
                : denied(context);
        });
    }

    private static bool IsManagementApi(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<EnvironmentAdmission>() is not null ||
        context.GetEndpoint()?.Metadata.GetMetadata<InstallationDirectory>() is not null;
}
