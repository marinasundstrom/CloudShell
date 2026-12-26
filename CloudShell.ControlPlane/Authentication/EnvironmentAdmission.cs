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

    internal const string VersionClaim = "cloudshell.membership-version";
    internal sealed record LocalMember(string? Issuer, string Version, bool Suspended, bool Owner);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, LocalMember> accepted = new();
    internal SemaphoreSlim EnrollmentChanges { get; } = new(1, 1);
    internal SemaphoreSlim MembershipChanges { get; } = new(1, 1);

    internal void AdmitLocal(string userId, string? bearerIssuer, string version, bool suspended, bool owner = false) =>
        accepted[userId] = new(bearerIssuer, version, suspended, owner);

    internal bool IsOwner(string id) => accepted.GetValueOrDefault(id)?.Owner == true;

    internal LocalMember? ManagedMember(string id) =>
        IsOwner(id) || membership.MembersOf(Identity.EnvironmentId).Any(m => m.Subject == id) ? null : accepted.GetValueOrDefault(id);

    internal IEnumerable<(string Issuer, string Subject)> Members =>
        membership.MembersOf(Identity.EnvironmentId).Union(accepted.Keys.Select(id => (ClaimsIdentity.DefaultIssuer, id)));

    internal bool CanEnter(ClaimsPrincipal caller, string id)
    {
        if (membership.CanEnter(caller, id)) return true;
        if (accepted.IsEmpty || !StringComparer.OrdinalIgnoreCase.Equals(id, Identity.EnvironmentId) ||
            caller.Identities.ToArray() is not [{ IsAuthenticated: true } identity]) return false;
        var subjects = identity.Claims.Where(c => c.Type is "sub" or ClaimTypes.NameIdentifier)
            .Select(c => (c.Issuer, c.Value)).Distinct().ToArray();
        return subjects is [var subject] && accepted.TryGetValue(subject.Value, out var member) &&
            !member.Suspended && (subject.Issuer == ClaimsIdentity.DefaultIssuer || subject.Issuer == member.Issuer) &&
            (member.Version.Length == 0 || identity.HasClaim(VersionClaim, member.Version));
    }

    public bool Allows(ClaimsPrincipal caller) => CanEnter(caller, Identity.EnvironmentId);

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
