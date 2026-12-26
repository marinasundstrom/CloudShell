using System.Net;
using System.Text.Json;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.ResourceManager.Orchestration;

public sealed class DefaultContainerHostSettingsStore : IDefaultContainerHostSettingsProvider
{
    private readonly object gate = new();
    private readonly IConfiguration configuration;
    private readonly string path;
    private DefaultContainerHostSettings saved;

    public DefaultContainerHostSettingsStore(IConfiguration configuration, IHostEnvironment environment)
    {
        this.configuration = configuration;
        path = CloudShellDataDirectory.ResolvePath("Data/container-host-settings.json", configuration, environment);
        saved = File.Exists(path)
            ? JsonSerializer.Deserialize<DefaultContainerHostSettings>(File.ReadAllText(path)) ?? new()
            : new();
    }

    public DefaultContainerHostSettings Get() => Snapshot().Effective;

    public DefaultContainerHostSettingsSnapshot Snapshot()
    {
        lock (gate)
        {
            var fields = new List<string>();
            string? Configured(string name, bool docker = true)
            {
                var value = configuration[$"CloudShell:ContainerHost:{name}"];
                if (value is null && docker)
                    value = configuration[$"CloudShell:Docker:{name}"];
                if (value is not null) fields.Add(name);
                return value?.Trim();
            }
            var kindText = Configured(nameof(DefaultContainerHostSettings.Kind), docker: false);
            var kind = kindText is null ? saved.Kind : Enum.Parse<ContainerHostKind>(kindText, ignoreCase: true);
            var effective = new DefaultContainerHostSettings(kind,
                Configured(nameof(DefaultContainerHostSettings.Endpoint), kind == ContainerHostKind.Docker) ?? saved.Endpoint,
                Configured(nameof(DefaultContainerHostSettings.ServiceHost), kind == ContainerHostKind.Docker) ?? saved.ServiceHost,
                Configured(nameof(DefaultContainerHostSettings.PortBindAddress), kind == ContainerHostKind.Docker) ?? saved.PortBindAddress);
            effective = effective with
            {
                Endpoint = Optional(effective.Endpoint),
                ServiceHost = Optional(effective.ServiceHost),
                PortBindAddress = Optional(effective.PortBindAddress)
            };
            if (new[] { saved.Endpoint, effective.Endpoint }.Any(endpoint =>
                !string.IsNullOrWhiteSpace(endpoint) && !IsValidEndpoint(endpoint)))
            {
                throw new InvalidOperationException("Default container host endpoint configuration is invalid. Use an absolute endpoint without passwords, query parameters, or fragments.");
            }
            return new(saved, effective, fields);
        }
    }

    public DefaultContainerHostSettingsResult Save(DefaultContainerHostSettings settings)
    {
        settings = settings with
        {
            Endpoint = Optional(settings.Endpoint), ServiceHost = Optional(settings.ServiceHost),
            PortBindAddress = Optional(settings.PortBindAddress)
        };
        var errors = new List<string>();
        if (!Enum.IsDefined(settings.Kind)) errors.Add("Select a valid container host kind.");
        if (settings.Endpoint is { } endpoint && !IsValidEndpoint(endpoint))
            errors.Add("Use an absolute host endpoint without passwords, query parameters, or fragments.");
        if (settings.Kind != ContainerHostKind.Docker && settings.Endpoint is null)
            errors.Add("An endpoint is required for this container host kind.");
        if (settings.ServiceHost is { } host && Uri.CheckHostName(host) == UriHostNameType.Unknown)
            errors.Add("The service hostname must be a DNS name or IP address.");
        if (settings.PortBindAddress is { } bind && !IPAddress.TryParse(bind, out _))
            errors.Add("The port bind address must be an IP address.");
        if (errors.Count > 0) return new(null, errors);
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings));
                File.Move(temporaryPath, path, overwrite: true);
                saved = settings;
            }
            finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
            return new(Snapshot(), []);
        }
    }

    private static bool IsValidEndpoint(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) &&
        uri.Scheme is "unix" or "npipe" or "ssh" or "tcp" or "http" or "https" or "local" &&
        (uri.UserInfo.Length == 0 || uri.Scheme == "ssh" && !Uri.UnescapeDataString(uri.UserInfo).Contains(':')) &&
        string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

    private static string? Optional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class DefaultContainerHostSettingsManager(
    DefaultContainerHostSettingsStore store,
    ICloudShellAuthorizationService authorization,
    IResourceManagerStore? resources = null) : IDefaultContainerHostSettingsManager
{
    public Task<DefaultContainerHostSettingsSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var configure = authorization.HasPermission(CloudShellPermissions.ControlPlane.Configure);
        RequirePermission(configure ? CloudShellPermissions.ControlPlane.Configure : CloudShellPermissions.ControlPlane.Read);
        return Task.FromResult(store.Snapshot() with { CanConfigure = configure });
    }

    public Task<DefaultContainerHostSettingsResult> SaveAsync(
        DefaultContainerHostSettings settings, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequirePermission(CloudShellPermissions.ControlPlane.Configure);
        if (settings != store.Snapshot().Saved && resources?.GetResources().Any(resource =>
            resource.DependsOn.Contains("cloudshell.container-host:default", StringComparer.OrdinalIgnoreCase) &&
            resource.State is ResourceState.Running or ResourceState.Starting or ResourceState.Stopping or ResourceState.Paused or ResourceState.Degraded) == true)
        {
            return Task.FromResult(new DefaultContainerHostSettingsResult(null,
                ["Stop workloads using the implicit container host before changing its settings."]));
        }
        var result = store.Save(settings);
        return Task.FromResult(result.Settings is { } saved
            ? result with { Settings = saved with { CanConfigure = true } }
            : result);
    }

    private void RequirePermission(string permission)
    {
        if (!authorization.IsAuthenticated || !authorization.HasPermission(permission))
            throw new UnauthorizedAccessException("You do not have permission to access default container host settings.");
    }
}
