using System.Net.Http.Json;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.Client;

/// <summary>Host-owned authorization and credential resolution for the current caller.</summary>
public interface IControlPlaneEnvironmentAccess
{
    /// <summary>
    /// Deny unauthorized callers before returning a fresh, destination-bound credential.
    /// Never reuse a cached credential across callers or destinations. The destination
    /// Control Plane must still authorize each operation. Implementations are scoped.
    /// </summary>
    ValueTask<ControlPlaneEnvironmentAuthorization> AuthorizeAsync(
        ControlPlaneEnvironmentConnection environment, CancellationToken cancellationToken = default);
}

public sealed record ControlPlaneEnvironmentAuthorization(
    ControlPlaneCredential Credential, IReadOnlyList<string> Scopes)
{
    internal CancellationToken SessionEnded { get; init; }
    internal CancellationToken PrincipalChanged { get; init; }
}

/// <summary>Creates independent client bundles; it has no mutable current environment.</summary>
public sealed class ControlPlaneEnvironmentConnectionFactory(
    ControlPlaneEnvironmentCatalog catalog,
    IControlPlaneEnvironmentAccess access,
    IHttpMessageHandlerFactory handlers)
{
    internal const string TransportName = "CloudShell.Environment.Transport";

    public async ValueTask<BoundControlPlaneEnvironment> ConnectAsync(
        string environmentId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!catalog.TryGet(environmentId, out var environment))
            throw new ArgumentException("The environment is not registered.", nameof(environmentId));

        var authorization = await access.AuthorizeAsync(environment!, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(authorization.Credential);
        ArgumentNullException.ThrowIfNull(authorization.Scopes);
        return Create(environment!, authorization, handlers.CreateHandler(TransportName));
    }

    internal static BoundControlPlaneEnvironment Create(ControlPlaneEnvironmentConnection environment,
        ControlPlaneEnvironmentAuthorization authorization, HttpMessageHandler transport, CloudShellContext? context = null)
    {
        var options = new RemoteControlPlaneOptions
        {
            BaseAddress = environment.BaseAddress,
            Credential = new() { Scopes = authorization.Scopes.ToArray() }
        };
        var authentication = new ControlPlaneAuthenticationHandler(authorization.Credential, Options.Create(options))
        {
            InnerHandler = new PooledTransport(transport)
        };
        var boundary = new DestinationBoundary(environment.BaseAddress) { InnerHandler = authentication };
        var client = new HttpClient(boundary) { BaseAddress = environment.BaseAddress };
        if (context is not null)
            client.DefaultRequestHeaders.Add(CloudShellConnectionIdentity.Header, context.Identity.ToHeaderValue());
        return new BoundControlPlaneEnvironment(environment, client, authorization, boundary) { Context = context };
    }

    // The factory owns the pooled transport lifetime; disposing one connection must
    // not tear down the transport used by another connection.
    private sealed class PooledTransport(HttpMessageHandler handler) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker invoker = new(handler, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            invoker.SendAsync(request, cancellationToken);
        protected override void Dispose(bool disposing)
        {
            if (disposing) invoker.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class DestinationBoundary(Uri address) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is not { IsAbsoluteUri: true } target || !address.IsBaseOf(target) ||
                !string.IsNullOrEmpty(target.UserInfo))
                throw new InvalidOperationException("The request is outside the selected Control Plane destination.");
            return base.SendAsync(request, cancellationToken);
        }
    }
}

/// <summary>
/// An owned connection to one environment. Dispose after its operations finish or
/// are cancelled. All projections share the same destination and credential binding.
/// </summary>
public sealed partial class BoundControlPlaneEnvironment : IDisposable
{
    private readonly HttpClient client;

    internal BoundControlPlaneEnvironment(ControlPlaneEnvironmentConnection environment, HttpClient client,
        ControlPlaneEnvironmentAuthorization authorization, HttpMessageHandler transport)
    {
        this.transport = transport;
        this.client = client;
        Environment = environment;
        ControlPlane = new RemoteControlPlane(client, Ended, authorization.SessionEnded, authorization.PrincipalChanged);
        Settings = new RemoteCloudShellUserSettingsProvider(client);
        TagColors = new RemoteResourceTagColorManager(client);
        ContainerHostSettings = new RemoteDefaultContainerHostSettingsManager(client);
    }

    internal HttpClient Client => client;
    public CloudShellContext? Context { get; internal init; }
    public ControlPlaneEnvironmentConnection Environment { get; }
    public IControlPlane ControlPlane { get; }
    public ICloudShellControlPlaneUserSettingsProvider Settings { get; }
    public IResourceTagColorManager TagColors { get; }
    public IDefaultContainerHostSettingsManager ContainerHostSettings { get; }
    public Task<CloudShellCaller?> GetCallerAsync(CancellationToken cancellationToken = default) =>
        client.GetFromJsonAsync<CloudShellCaller>("api/control-plane/v1/whoami", cancellationToken);

    public Task<ControlPlaneEnvironmentIdentity?> GetIdentityAsync(CancellationToken cancellationToken = default) =>
        client.GetFromJsonAsync<ControlPlaneEnvironmentIdentity>("api/control-plane/v1/environment", cancellationToken);

    private readonly CancellationTokenSource ended = new();
    public CancellationToken Ended => ended.Token;

    public void Dispose()
    {
        client.Dispose();
        _ = ended.CancelAsync();
    }
}

public static class ControlPlaneEnvironmentConnectionFactoryServiceCollectionExtensions
{
    /// <summary>
    /// Registers opt-in connection creation. The host must register a catalog and a
    /// scoped IControlPlaneEnvironmentAccess; no anonymous or privileged fallback exists.
    /// Existing default domain-manager registrations are not replaced.
    /// </summary>
    public static IServiceCollection AddControlPlaneEnvironmentConnections(this IServiceCollection services)
    {
        services.AddHttpClient(ControlPlaneEnvironmentConnectionFactory.TransportName)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            });
        services.TryAddScoped<ControlPlaneEnvironmentConnectionFactory>();
        return services;
    }
}
