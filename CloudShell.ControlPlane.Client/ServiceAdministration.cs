using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;

namespace CloudShell.ControlPlane.Client;

public sealed class ServiceDestination
{
    public string Id { get; set; } = "";
    public string InstallationId { get; set; } = "";
    public string TenantId { get; set; } = "";
    public string EnvironmentId { get; set; } = "";
    public Uri? BaseAddress { get; set; }
    public string ConnectionProfile { get; set; } = "";
}

public static class ServiceAdministrationExtensions
{
    /// <summary>Requires a scoped delegated token provider. Does not register any resource connections.</summary>
    public static IServiceCollection AddServiceAdministration(this IServiceCollection services,
        IEnumerable<ServiceDestination> destinations)
    {
        services.AddSingleton(new ServiceCatalog(destinations));
        services.AddHttpClient(ServiceAdministration.TransportName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<DelegatedEnvironmentCredentialResolver>();
        services.AddScoped<IServiceAdministration, ServiceAdministration>();
        return services;
    }
}

internal sealed record ServiceEntry(ServiceTenantTarget Target, ControlPlaneEnvironmentConnection Connection);

internal sealed class ServiceCatalog
{
    private readonly Dictionary<string, ServiceEntry> entries = new(StringComparer.OrdinalIgnoreCase);
    internal IEnumerable<ServiceEntry> Entries => entries.Values;
    internal ServiceEntry? Find(string id) => entries.GetValueOrDefault(id);

    public ServiceCatalog(IEnumerable<ServiceDestination> destinations)
    {
        var addresses = new HashSet<Uri>();
        var scopes = new HashSet<ServiceTenantScope>();
        foreach (var item in destinations)
        {
            var id = TenantMembership.RequireId(item.Id);
            var scope = new ServiceTenantScope(TenantMembership.RequireId(item.InstallationId),
                TenantMembership.RequireId(item.TenantId), TenantMembership.RequireId(item.EnvironmentId));
            var address = item.BaseAddress;
            if (address is not { IsAbsoluteUri: true, Scheme: "https", UserInfo: "", Query: "", Fragment: "" })
                throw new ArgumentException("Service destinations require HTTPS without credentials, queries or fragments.");
            address = new(address.AbsoluteUri.TrimEnd('/') + "/");
            var connection = new ControlPlaneEnvironmentConnection(id, id, address, TenantMembership.RequireId(item.ConnectionProfile));
            if (!scopes.Add(scope) || !addresses.Add(address) || !entries.TryAdd(id, new(new(id, scope), connection)))
                throw new ArgumentException("Each service destination requires a unique ID, address and assignment.");
        }
    }
}

internal sealed class ServiceAdministration(ServiceCatalog catalog, DelegatedEnvironmentCredentialResolver credentials,
    ICloudShellAuthorizationService authorization, IHttpMessageHandlerFactory handlers) : IServiceAdministration
{
    internal const string TransportName = "CloudShell.ServiceAdministration";
    private const string Api = "api/control-plane/v1/administration";
    public bool CanBrowse => authorization.IsAuthenticated &&
        authorization.HasPermission(CloudShellPermissions.Administration.ReadServiceDirectory);
    private bool CanManage => CanBrowse && authorization.HasPermission(CloudShellPermissions.Administration.ManageTenants);

    public async Task<ServiceTenantCatalog> ListAsync(CancellationToken token = default)
    {
        if (!CanBrowse) return new([], false);
        var results = new System.Collections.Concurrent.ConcurrentBag<ServiceTenantTarget>();
        var incomplete = 0;
        var caller = await credentials.GetCallerAsync(token);
        await Parallel.ForEachAsync(catalog.Entries, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 4 },
            async (entry, ct) =>
            {
                var target = await ExecuteAsync(entry, async (client, inner) =>
                {
                    var access = await client.GetFromJsonAsync<ControlPlaneAdministration>(Api, inner);
                    var scope = entry.Target.Scope;
                    return access is { CanReadServiceDirectory: true } && access.InstallationId == scope.InstallationId &&
                        access.TenantId == scope.TenantId && access.EnvironmentId == scope.EnvironmentId ? entry.Target : null;
                }, ct);
                if (target is not null) results.Add(target);
                else Interlocked.Exchange(ref incomplete, 1);
            });
        if (!CanBrowse || !ReferenceEquals(caller, await credentials.GetCallerAsync(token))) return new([], true);
        return new(results.OrderBy(t => t.Scope.TenantId).ThenBy(t => t.Scope.InstallationId)
            .ThenBy(t => t.Scope.EnvironmentId).ToArray(), incomplete != 0);
    }

    public Task<ServiceTenantReport?> InspectAsync(string id, CancellationToken token = default) =>
        ExecuteAsync(catalog.Find(id), async (client, ct) =>
        {
            var report = await client.GetFromJsonAsync<ServiceTenantReport>(Api + "/service", ct);
            if (report is null || report.Scope != catalog.Find(id)!.Target.Scope ||
                report.Directory.TenantId != report.Scope.TenantId || report.Directory.EnvironmentId != report.Scope.EnvironmentId ||
                report.Usage is { } usage && (usage.TenantId != report.Scope.TenantId || usage.EnvironmentId != report.Scope.EnvironmentId))
                return null;
            return report with
            {
                InvitationsPaused = CanManage ? report.InvitationsPaused : null,
                Usage = authorization.HasPermission(CloudShellPermissions.Administration.ReadUsage) ? report.Usage : null
            };
        }, token);

    public async Task<bool> SetInvitationsPausedAsync(string id, bool paused, CancellationToken token = default) =>
        CanManage && await ExecuteAsync(catalog.Find(id), async (client, ct) =>
        {
            if (!CanManage) return null;
            using var response = await client.PutAsJsonAsync(Api + "/service/enrollment", paused, ct);
            return response.StatusCode == HttpStatusCode.NoContent ? catalog.Find(id) : null;
        }, token) is not null;

    private async Task<T?> ExecuteAsync<T>(ServiceEntry? entry,
        Func<HttpClient, CancellationToken, Task<T?>> operation, CancellationToken token) where T : class
    {
        if (entry is null || !CanBrowse) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var caller = await credentials.GetCallerAsync(timeout.Token);
            if (caller.Identity?.IsAuthenticated != true) return null;
            var grant = await credentials.ResolveAsync(caller, entry.Connection, timeout.Token);
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, grant.SessionEnded, grant.PrincipalChanged);
            var ct = lifetime.Token;
            using var connection = ControlPlaneEnvironmentConnectionFactory.Create(entry.Connection, grant, handlers.CreateHandler(TransportName));
            var identity = (await connection.GetCallerAsync(ct))?.Identity;
            var expected = entry.Target.Scope;
            if (identity is null || identity.InstallationId != expected.InstallationId ||
                identity.TenantId != expected.TenantId || identity.EnvironmentId != expected.EnvironmentId || !CanBrowse)
                return null;
            connection.Client.DefaultRequestHeaders.Add(CloudShellConnectionIdentity.Header, identity.ToHeaderValue());
            var result = await operation(connection.Client, ct);
            ct.ThrowIfCancellationRequested();
            return CanBrowse ? result : null;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // Remote exceptions can include endpoints, identities or provider diagnostics.
            return null;
        }
    }
}
