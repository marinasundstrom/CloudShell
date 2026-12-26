using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Shell;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Client;

/// <summary>Exact shell origins mapped to administrator-configured catalog IDs.</summary>
public sealed class EnvironmentRoutes
{
    private readonly Dictionary<string, string> origins = new(StringComparer.OrdinalIgnoreCase);

    internal IReadOnlyDictionary<string, Uri> Destinations => destinations;
    private readonly Dictionary<string, Uri> destinations = new(StringComparer.OrdinalIgnoreCase);

    public EnvironmentRoutes(IReadOnlyDictionary<string, string> routes)
    {
        if (routes.Count == 0)
            throw new ArgumentException("At least one environment route is required.", nameof(routes));
        foreach (var (id, value) in routes)
        {
            TenantMembership.RequireId(id);
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                uri.UserInfo != "" || uri.PathAndQuery != "/" || uri.Fragment != "" ||
                !origins.TryAdd(uri.GetLeftPart(UriPartial.Authority), id) ||
                !destinations.TryAdd(id, uri))
                throw new ArgumentException("Each environment requires a unique HTTPS shell origin.", nameof(routes));
        }
    }

    public string? Resolve(Uri location) =>
        location.IsAbsoluteUri && location.UserInfo == ""
            ? origins.GetValueOrDefault(location.GetLeftPart(UriPartial.Authority)) : null;
}

public static class EnvironmentRouteExtensions
{
    /// <summary>Creates one adapter per admitted scope. Use the supplied bundle for
    /// operations and stop background work when its lifetime ends.</summary>
    public static IServiceCollection AddRoutedProviderAdapter<T>(this IServiceCollection services,
        Func<BoundControlPlaneEnvironment, T> create) where T : class
    {
        ArgumentNullException.ThrowIfNull(create);
        return services.AddKeyedScoped<T>(typeof(ICloudShellEnvironmentBinding),
            (provider, _) => create(provider.GetRequiredService<EnvironmentBinding>().Connection));
    }

    public static IServiceCollection AddEnvironmentRoutedControlPlane(this IServiceCollection services,
        IReadOnlyDictionary<string, string> routes)
    {
        if (services.Any(s => s.ServiceType == typeof(IControlPlane)))
            throw new InvalidOperationException("Environment routes require exclusive ownership of the Control Plane.");

        services.AddSingleton(new EnvironmentRoutes(routes));
        services.PostConfigure<CloudShellUserSettingsOptions>(options =>
            options.Storage = CloudShellUserSettingsStorage.ControlPlane);
        services.AddControlPlaneEnvironmentConnections();
        services.AddScoped<EnvironmentBinding>();
        services.AddScoped<CircuitHandler, EnvironmentReconnectHandler>();
        services.AddScoped<ICloudShellEnvironmentBinding>(sp => sp.GetRequiredService<EnvironmentBinding>());
        services.AddScoped(sp => sp.GetRequiredService<EnvironmentBinding>().Connection.ControlPlane);
        services.AddScoped(sp => sp.GetRequiredService<EnvironmentBinding>().Connection.Settings);
        services.AddScoped(sp => sp.GetRequiredService<EnvironmentBinding>().Connection.TagColors);
        services.AddScoped(sp => sp.GetRequiredService<EnvironmentBinding>().Connection.ContainerHostSettings);
        ControlPlaneClientServiceCollectionExtensions.AddDomainManagers(services);
        return services;
    }
}

internal sealed class EnvironmentBinding : ICloudShellEnvironmentBinding, IManagedBlobStorageBinding, ICloudShellEnvironmentSwitcher, IDisposable
{
    private readonly EnvironmentRoutes routes;
    private readonly ControlPlaneEnvironmentConnectionFactory factory;
    private readonly AuthenticationStateProvider authentication;
    private readonly TenantMembership membership;
    private readonly IDelegatedCookieSessions? sessions;
    private readonly Lock gate = new();
    private CancellationTokenRegistration registration;
    private BoundControlPlaneEnvironment? connection;
    private bool started;
    private bool ended;

    public EnvironmentBinding(EnvironmentRoutes routes, ControlPlaneEnvironmentConnectionFactory factory,
        AuthenticationStateProvider authentication, TenantMembership membership, IDelegatedCookieSessions? sessions = null)
    {
        this.routes = routes;
        this.factory = factory;
        this.authentication = authentication;
        this.membership = membership;
        this.sessions = sessions;
        authentication.AuthenticationStateChanged += AuthenticationChanged;
    }

    public event Action? Invalidated;
    public string? DisplayName { get { lock (gate) return connection?.Environment.DisplayName; } }
    internal BoundControlPlaneEnvironment Connection
    {
        get { lock (gate) return connection ?? throw new UnauthorizedAccessException("No authorized environment."); }
    }

    public HttpClient? ConnectBlobStorage(string resourceId, string endpoint, string permission)
    {
        lock (gate) return connection?.ConnectBlobStorage(resourceId, endpoint, permission);
    }

    public async Task<bool> BindAsync(Uri location, CancellationToken cancellationToken)
    {
        var id = routes.Resolve(location);
        lock (gate)
        {
            if (ended || id is null) return false;
            if (started) return connection?.Environment.Id.Equals(id, StringComparison.OrdinalIgnoreCase) == true;
            started = true;
        }

        BoundControlPlaneEnvironment? candidate = null;
        try
        {
            var user = (await authentication.GetAuthenticationStateAsync().WaitAsync(cancellationToken)).User;
            if (!membership.CanEnter(user, id)) return false;
            var lifetime = sessions?.GetSessionEnded(user) ?? CancellationToken.None;
            var subscription = lifetime.Register(Invalidate);
            lock (gate)
            {
                if (ended)
                {
                    subscription.Unregister();
                    return false;
                }
                registration = subscription;
            }

            candidate = await factory.ConnectAsync(id, cancellationToken);
            if (!await AdmittedAsync(candidate, cancellationToken)) return false;
            lock (gate)
            {
                if (ended || lifetime.IsCancellationRequested || cancellationToken.IsCancellationRequested)
                    return false;
                connection = candidate;
                candidate = null;
                return true;
            }
        }
        catch (Exception error) when (error is UnauthorizedAccessException or HttpRequestException or
            System.Text.Json.JsonException or OperationCanceledException or ArgumentException)
        {
            return false;
        }
        finally
        {
            candidate?.Dispose();
        }
    }

    private async Task<bool> AdmittedAsync(BoundControlPlaneEnvironment target, CancellationToken cancellationToken)
    {
        var identity = await target.GetIdentityAsync(cancellationToken);
        return identity?.TenantId == membership.TenantId &&
            string.Equals(identity.EnvironmentId, target.Environment.Id, StringComparison.OrdinalIgnoreCase);
    }

    private void AuthenticationChanged(Task<AuthenticationState> state)
    {
        lock (gate)
        {
            if (!started || ended) return;
            if (sessions.IsSameLogin(registration.Token, state)) return;
        }
        Invalidate();
    }

    internal async Task RevalidateAsync(CancellationToken cancellationToken)
    {
        BoundControlPlaneEnvironment? target;
        CancellationToken login;
        lock (gate)
        {
            target = connection;
            login = registration.Token;
        }
        if (target is null) return;

        try
        {
            var state = authentication.GetAuthenticationStateAsync();
            if (sessions.IsSameLogin(login, state) && membership.CanEnter(state.Result.User, target.Environment.Id) &&
                await AdmittedAsync(target, cancellationToken)) return;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or HttpRequestException or
            System.Text.Json.JsonException or OperationCanceledException or ObjectDisposedException)
        {
            // The old circuit cannot continue without fresh destination admission.
        }
        Invalidate();
    }

    private int switching;
    public Uri? NextOrigin { get; private set; }

    public async Task<IReadOnlyList<EnvironmentChoice>> ListChoicesAsync(CancellationToken cancellationToken = default)
    {
        BoundControlPlaneEnvironment? active;
        lock (gate) active = connection;
        if (active is null) return [];

        var choices = new List<EnvironmentChoice>
        {
            new(active.Environment.Id, active.Environment.DisplayName, true)
        };
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, active.Ended);
        foreach (var id in routes.Destinations.Keys)
        {
            if (id.Equals(active.Environment.Id, StringComparison.OrdinalIgnoreCase)) continue;
            if (await ProbeAsync(id, lifetime.Token) is { } choice) choices.Add(choice);
            if (lifetime.IsCancellationRequested) return [];
        }
        lock (gate) return connection == active ? choices : [];
    }

    private async Task<EnvironmentChoice?> ProbeAsync(string id, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var user = (await authentication.GetAuthenticationStateAsync().WaitAsync(timeout.Token)).User;
            if (!membership.CanEnter(user, id)) return null;
            using var candidate = await factory.ConnectAsync(id, timeout.Token);
            if (await AdmittedAsync(candidate, timeout.Token) && !timeout.IsCancellationRequested)
                return new(candidate.Environment.Id, candidate.Environment.DisplayName, false);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or HttpRequestException or
            System.Text.Json.JsonException or OperationCanceledException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // Failure of an optional destination must not disturb the current binding.
        }
        return null;
    }

    public async Task<EnvironmentSwitchResult> SwitchAsync(string id, Func<CancellationToken, Task<bool>> confirm,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref switching, 1) != 0) return EnvironmentSwitchResult.Stayed;
        try
        {
            BoundControlPlaneEnvironment? active;
            lock (gate) active = connection;
            if (active is null || !routes.Destinations.TryGetValue(id, out var origin) ||
                active.Environment.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                return EnvironmentSwitchResult.Unavailable;

            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, active.Ended);
            if (await ProbeAsync(id, lifetime.Token) is null || lifetime.IsCancellationRequested)
                return EnvironmentSwitchResult.Unavailable;
            if (!await confirm(lifetime.Token) || lifetime.IsCancellationRequested)
                return EnvironmentSwitchResult.Stayed;
            return End(origin) ? EnvironmentSwitchResult.Departing : EnvironmentSwitchResult.Unavailable;
        }
        finally { Volatile.Write(ref switching, 0); }
    }

    private void Invalidate() => End(null);

    private bool End(Uri? nextOrigin)
    {
        BoundControlPlaneEnvironment? previous;
        lock (gate)
        {
            if (ended) return false;
            NextOrigin = nextOrigin;
            ended = true;
            previous = connection;
            connection = null;
        }
        registration.Unregister();
        previous?.Dispose();
        Invalidated?.Invoke();
        return true;
    }

    public void Dispose()
    {
        authentication.AuthenticationStateChanged -= AuthenticationChanged;
        Invalidate();
    }
}

internal sealed class EnvironmentReconnectHandler(EnvironmentBinding binding) : CircuitHandler
{
    private bool connected;

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        if (connected) return binding.RevalidateAsync(cancellationToken);
        connected = true;
        return Task.CompletedTask;
    }
}
