using CloudShell.Abstractions.Usage;
using CloudShell.Abstractions.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.ControlPlane.Authentication;

namespace CloudShell.ControlPlane.Hosting;

internal sealed class AdministrationManager(ICloudShellAuthorizationService authorization,
    IOptions<CloudShellAuthenticationOptions> options, IServiceScopeFactory scopes, AccessAudit audit,
    IAccountService accounts, IUsageStore usage, InstallationDirectory? directory = null, EnvironmentAdmission? admission = null,
    ResourceStorage? storage = null, TenantIdentityProvider? provider = null) : IAdministrationManager
{
    public Task<ControlPlaneAdministration?> GetAdministrationAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Describe());
    }

    public Task<AdministrationUsage?> GetAdministrationUsageAsync(CancellationToken cancellationToken = default)
    {
        using var attempt = audit.Begin(authorization, "summarize-usage", "environment", cancellationToken);
        attempt.Outcome = "unavailable";
        cancellationToken.ThrowIfCancellationRequested();
        if (Describe() is not { CanReadUsage: true } access) return Task.FromResult<AdministrationUsage?>(null);

        var now = DateTimeOffset.UtcNow;
        var from = now.AddHours(-24);
        var samples = usage.GetSamples(maxSamples: 10_000, from: from, to: now)
            .Where(s => double.IsFinite(s.Value)).ToArray();
        var measurements = samples.GroupBy(s => (s.Name, s.Unit))
            .Select(g => new UsageMeasurement(g.Key.Name, g.Key.Unit, g.Count(), g.Average(s => s.Value), g.Max(s => s.Value)))
            .OrderBy(row => row.Name).ThenBy(row => row.Unit).ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        if (Describe()?.CanReadUsage != true) return Task.FromResult<AdministrationUsage?>(null);
        attempt.Outcome = "summarized";
        return Task.FromResult<AdministrationUsage?>(new(access.TenantId, access.EnvironmentId, from, now,
            samples.Select(s => s.ResourceId).Distinct(StringComparer.OrdinalIgnoreCase).Count(), measurements));
    }

    public async Task<MembershipDirectory?> GetMembershipDirectoryAsync(CancellationToken cancellationToken = default)
    {
        using var attempt = audit.Begin(authorization, "list-members", "directory", cancellationToken);
        attempt.Outcome = "unavailable";
        bool Allowed() => Describe() is { CanReadMembers: true } or { CanReadServiceDirectory: true };
        if (!Allowed()) return null;

        var rows = new List<DirectoryMember>();
        await using var scope = scopes.CreateAsyncScope();
        var users = accounts.SupportsLocalUserAdministration
            ? scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>() : null;
        var authority = options.Value.BuiltInAuthority;
        var local = new HashSet<string>(StringComparer.Ordinal);
        if (admission is not null)
        {
            foreach (var (issuer, subject) in admission.Members)
            {
                if (users is not null && (issuer == ClaimsIdentity.DefaultIssuer || authority.Enabled && issuer == authority.Issuer))
                    local.Add(subject);
                else
                    rows.Add(new(subject, issuer, []));
            }
        }
        else if (users is not null)
            local.UnionWith(users.Users.Select(u => u.Id));

        foreach (var id in local)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var user = await users!.FindByIdAsync(id);
            if (user is null) rows.Add(new(id, "Unresolved", []));
            else
            {
                var managed = admission?.ManagedMember(id);
                rows.Add(new(user.Email ?? user.UserName ?? id, provider is null ? "Identity" : "OpenID Connect",
                    (await users.GetRolesAsync(user)).Order().ToArray(),
                    managed is not null, managed?.Suspended == true));
            }
        }

        if (!Allowed()) return null;
        attempt.Outcome = "listed";
        return new(admission?.Identity.TenantId, admission?.Identity.EnvironmentId ?? directory?.EnvironmentId,
            rows.OrderBy(r => r.Identifier, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private ControlPlaneAdministration? Describe()
    {
        if (!authorization.IsAuthenticated) return null;
        var configure = authorization.HasPermission(CloudShellPermissions.ControlPlane.Configure);
        var read = configure || authorization.HasPermission(CloudShellPermissions.ControlPlane.Read);
        var caller = authorization as ClaimsCloudShellAuthorizationService;
        var operators = caller?.CanDiscoverOperatorReview == true;
        var service = options.Value.Enabled && authorization.HasPermission(CloudShellPermissions.Administration.ReadServiceDirectory);
        var members = admission is not null && authorization.HasPermission(CloudShellPermissions.Administration.ReadMembers);
        var invite = members && accounts.LocalUserStoreKind == CloudShellLocalUserStoreKind.Persistent &&
            authorization.HasPermission(CloudShellPermissions.Administration.InviteMembers);
        if (!read && !operators && !members && !service) return null;

        return new(directory?.InstallationId, admission?.Identity.TenantId,
            admission?.Identity.EnvironmentId ?? directory?.EnvironmentId,
            read, configure, operators, storage?.Lifecycle is not null && caller?.CanAdministerLifecycle == true,
            service, members, invite,
            (service || members) && authorization.HasPermission(CloudShellPermissions.Administration.ReadUsage));
    }
}
