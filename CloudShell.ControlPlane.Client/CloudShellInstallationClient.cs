using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using System.Net.Http.Json;

namespace CloudShell.ControlPlane.Client;

/// <summary>Discovers a trusted installation and opens independent, destination-verified connections.</summary>
public sealed class CloudShellInstallationClient
{
    private static readonly SocketsHttpHandler Transport = new()
    {
        AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    };
    private readonly HttpMessageHandler transport;
    private readonly ControlPlaneEnvironmentAuthorization authorization;
    private readonly Uri installation;

    public CloudShellInstallationClient(Uri address, ControlPlaneCredential credential)
        : this(address, credential, Transport) { }

    internal CloudShellInstallationClient(Uri address, ControlPlaneCredential credential, HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(credential);
        if (!address.IsAbsoluteUri || address.Scheme != "https" && !(address.Scheme == "http" && address.IsLoopback)
            || address.UserInfo != "" || address.Query != "" || address.Fragment != "")
            throw new ArgumentException("Use an HTTPS installation URL without credentials, query or fragment.");
        installation = new Uri(address.AbsoluteUri.TrimEnd('/') + "/");
        authorization = new(credential, ["ControlPlane.Access"]);
        transport = handler;
    }

    private async Task<CloudShellInstallation> DiscoverAsync(CancellationToken token)
    {
        using var root = ControlPlaneEnvironmentConnectionFactory.Create(
            new("installation", "Installation", installation, "installation"), authorization, transport);
        var directory = await root.Client.GetFromJsonAsync<CloudShellInstallation>("api/control-plane/v1/installation", token)
            ?? throw new InvalidDataException("Missing installation.");
        TenantMembership.RequireId(directory.InstallationId);
        if (directory.TenantId is not null) TenantMembership.RequireId(directory.TenantId);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (directory.Actor is not { Length: 64 } || !directory.Actor.All(char.IsAsciiHexDigit) ||
            directory.Environments is null || directory.Environments.Any(r => r is null ||
                !ids.Add(TenantMembership.RequireId(r.EnvironmentId)) ||
                !mounts.Add(CloudShellEnvironmentRoute.ValidateMount(r.Mount))))
            throw new InvalidDataException("Invalid installation directory.");
        return directory;
    }

    public async Task<IReadOnlyList<CloudShellContext>> ListAsync(CancellationToken cancellationToken = default)
    {
        var directory = await DiscoverAsync(cancellationToken);
        var available = new List<CloudShellContext>();
        foreach (var route in directory.Environments)
        {
            try
            {
                using var connection = await OpenAsync(directory, route, null, cancellationToken);
                available.Add(connection.Context!);
            }
            catch (Exception ex) when (ex is HttpRequestException or UnauthorizedAccessException or System.Text.Json.JsonException
                || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                // Inaccessible or offline destinations are never offered.
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return available;
    }

    public async Task<BoundControlPlaneEnvironment> ConnectAsync(string environmentId,
        CloudShellContext? expected = null, CancellationToken cancellationToken = default)
    {
        if (expected is not null && expected.Installation != installation) throw new UnauthorizedAccessException();
        var directory = await DiscoverAsync(cancellationToken);
        var route = directory.Environments.SingleOrDefault(r =>
            string.Equals(r.EnvironmentId, environmentId, StringComparison.OrdinalIgnoreCase));
        if (route is null) throw new UnauthorizedAccessException("Environment unavailable.");
        return await OpenAsync(directory, route, expected, cancellationToken);
    }

    private async Task<BoundControlPlaneEnvironment> OpenAsync(CloudShellInstallation directory,
        CloudShellEnvironmentRoute route, CloudShellContext? expected, CancellationToken token)
    {
        var identity = new CloudShellConnectionIdentity(directory.InstallationId, directory.TenantId,
            route.EnvironmentId, directory.Actor);
        var context = new CloudShellContext(installation, identity);
        if (expected is not null && expected != context) throw new UnauthorizedAccessException("Context changed.");
        var address = route.Mount == "" ? installation : new Uri(installation, route.Mount + "/");
        var connection = ControlPlaneEnvironmentConnectionFactory.Create(
            new(route.EnvironmentId, route.EnvironmentId, address, "installation"), authorization, transport, context);
        try
        {
            var actual = await connection.Client.GetFromJsonAsync<CloudShellConnectionIdentity>(
                "api/control-plane/v1/connection", token);
            if (actual != identity) throw new UnauthorizedAccessException("Destination mismatch.");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
