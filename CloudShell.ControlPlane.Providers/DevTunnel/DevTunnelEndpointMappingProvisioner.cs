using System.Collections.Concurrent;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.Hosting;
using GraphResource = CloudShell.ResourceModel.ResourceState;

namespace CloudShell.ControlPlane.Providers;

/// <summary>Owns sessions for mappings explicitly reconciled through the network resource.</summary>
public sealed class DevTunnelEndpointMappingProvisioner(
    IEndpointTunnelRuntime runtime,
    ResourceGraphModel graph, CloudShellWebUiTunnelTarget? webUiTarget = null) : BackgroundService, IResourceEndpointMappingProvisioner, IResourceEndpointMappingObservationSource
{
    private sealed record Entry(ResourceEndpointMappingProvisioningContext Context, Uri Target, EndpointTunnelConfiguration Configuration, IEndpointTunnelSession Session);
    private readonly ConcurrentDictionary<string, Entry> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private bool _stopped;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool CanProvisionEndpointMapping(ResourceEndpointMappingProvisioningContext context) =>
        context.ProviderResource.EffectiveTypeId == DevTunnelResourceTypeProvider.ResourceTypeId.ToString() &&
        context.ProviderResource.HasCapability("networking.developmentTunnel") &&
        string.Equals(context.ProviderResource.Provider, DevTunnelResourceTypeProvider.ProviderId, StringComparison.OrdinalIgnoreCase);

    public async Task<ResourceProcedureResult> ProvisionEndpointMappingAsync(
        ResourceEndpointMappingProvisioningContext context, CancellationToken cancellationToken = default)
    {
        if (!CanProvisionEndpointMapping(context)) throw new InvalidOperationException("Unsupported tunnel provider.");
        if (context.SourceEndpoint.Exposure != ResourceExposureScope.Public ||
            !string.Equals(context.SourceEndpoint.Protocol, "https", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Dev Tunnels requires an explicitly public HTTPS frontend endpoint.");
        var address = context.TargetEndpointNetworkMapping?.Address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var target))
            throw new InvalidOperationException("The tunnel target needs a resolved local endpoint mapping.");
        DevTunnelCliRuntime.ValidateTarget(target);
        if (context.TargetResource.Id == CloudShellWebUiTunnelTarget.ResourceId && webUiTarget?.IsAvailable(target) != true)
            throw new InvalidOperationException("The authenticated CloudShell WebUI target is not ready on this host.");
        var configuration = EndpointTunnelConfiguration.FromAttributes(context.ProviderResource.ResourceAttributes);
        if (configuration.Validate() is { } error) throw new InvalidOperationException(error);
        if (configuration.UrlMode == "reserved" && context.NetworkResource.ResourceEndpointMappings.Count > 1)
            throw new InvalidOperationException("Reserved tunnels currently support one mapping. Use a temporary tunnel for multiple mappings.");
        var key = Key(context.NetworkResource.Id, context.Mapping.Id);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_stopped) throw new InvalidOperationException("The tunnel host is stopping.");
            if (_sessions.TryGetValue(key, out var current))
            {
                if (current.Target == target && current.Configuration == configuration &&
                    current.Context.Mapping == context.Mapping && current.Session.IsRunning)
                    return ResourceProcedureResult.Completed("Tunnel endpoint is already hosted.");
                _sessions.TryRemove(key, out _);
                await current.Session.DisposeAsync();
            }
            var session = await runtime.StartAsync(target, configuration, cancellationToken);
            var publicAddress = session.PublicAddress;
            if (!session.IsRunning || !publicAddress.IsAbsoluteUri || publicAddress.Scheme != "https" ||
                publicAddress.UserInfo.Length != 0 || publicAddress.Query.Length != 0 || publicAddress.Fragment.Length != 0)
            {
                await session.DisposeAsync();
                throw new InvalidOperationException("The tunnel runtime did not return a usable HTTPS endpoint.");
            }
            _sessions[key] = new(context, target, configuration, session);
            return ResourceProcedureResult.Completed("Tunnel endpoint is hosted. Restart consumers to refresh startup discovery configuration.");
        }
        finally { _gate.Release(); }
    }

    public async Task StopNetworkAsync(string resourceId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            foreach (var (key, entry) in _sessions.ToArray())
            {
                if (!string.Equals(entry.Context.NetworkResource.Id, resourceId, StringComparison.OrdinalIgnoreCase)) continue;
                _sessions.TryRemove(key, out _);
                await entry.Session.DisposeAsync();
            }
        }
        finally { _gate.Release(); }
    }

    public IReadOnlyList<ResourceEndpointNetworkMapping> GetEndpointMappings()
    {
        return _sessions.Values.Where(entry => entry.Session.IsRunning && IsTargetAvailable(entry)).Select(entry =>
                new ResourceEndpointNetworkMapping(entry.Context.Mapping.Id, entry.Context.Mapping.Name,
                    entry.Context.Mapping.Target, entry.Session.PublicAddress.AbsoluteUri,
                    ResourceExposureScope.Public, entry.Context.NetworkResource.Id,
                    entry.Context.ProviderResource.Id, entry.Context.Mapping.Source.EndpointName)).ToArray();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                if (_sessions.IsEmpty) continue;
                var snapshot = await graph.GetSnapshotAsync(stoppingToken);
                var resources = snapshot.Resources.ToDictionary(resource => resource.EffectiveResourceId, StringComparer.OrdinalIgnoreCase);
                await _gate.WaitAsync(stoppingToken);
                try
                {
                    foreach (var (key, entry) in _sessions.ToArray())
                    {
                        if (entry.Session.IsRunning && IsTargetAvailable(entry) && IsStillConfigured(entry, resources)) continue;
                        _sessions.TryRemove(key, out _);
                        await entry.Session.DisposeAsync();
                    }
                }
                finally { _gate.Release(); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            await StopSessionsAsync(CancellationToken.None);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        // BackgroundService can be stopped before its worker enters ExecuteAsync.
        await StopSessionsAsync(cancellationToken);
    }

    private async Task StopSessionsAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_stopped) return;
            _stopped = true;
            var sessions = _sessions.Values.ToArray();
            _sessions.Clear();
            await Task.WhenAll(sessions.Select(entry => entry.Session.DisposeAsync().AsTask()));
        }
        finally { _gate.Release(); }
    }

    private bool IsTargetAvailable(Entry entry) => entry.Context.TargetResource.Id != CloudShellWebUiTunnelTarget.ResourceId ||
        webUiTarget?.IsAvailable(entry.Target) == true;

    private static bool IsStillConfigured(Entry entry, IReadOnlyDictionary<string, GraphResource> resources)
    {
        if (!resources.TryGetValue(entry.Context.ProviderResource.Id, out var provider) ||
            !resources.TryGetValue(entry.Context.NetworkResource.Id, out var network) ||
            !resources.ContainsKey(entry.Context.TargetResource.Id)) return false;
        if (provider.TypeId != DevTunnelResourceTypeProvider.ResourceTypeId ||
            !string.Equals(provider.ProviderId ?? DevTunnelResourceTypeProvider.ProviderId, DevTunnelResourceTypeProvider.ProviderId, StringComparison.OrdinalIgnoreCase)) return false;
        var endpoints = network.ResourceAttributeValues.GetObject<NetworkingEndpointValue[]>(
            VirtualNetworkResourceTypeProvider.Attributes.Endpoints) ?? [];
        if (!endpoints.Any(endpoint => endpoint.Name == entry.Context.Mapping.Source.EndpointName &&
            string.Equals(endpoint.Protocol, "https", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(endpoint.Exposure, "Public", StringComparison.OrdinalIgnoreCase))) return false;
        var attributes = provider.ResourceAttributeValues
            .Where(pair => pair.Value.TryGetScalarString(out _))
            .ToDictionary(pair => pair.Key.ToString(), pair => { pair.Value.TryGetScalarString(out var text); return text!; });
        if (EndpointTunnelConfiguration.FromAttributes(attributes) != entry.Configuration) return false;
        var mappings = network.ResourceAttributeValues.GetObject<NetworkingEndpointMappingValue[]>(
            VirtualNetworkResourceTypeProvider.Attributes.EndpointMappings) ?? [];
        return mappings.Any(mapping => string.Equals(mapping.Id, entry.Context.Mapping.Id, StringComparison.OrdinalIgnoreCase) &&
            mapping.Provider?.Value == entry.Context.ProviderResource.Id &&
            mapping.Target.Resource.Value == entry.Context.Mapping.Target.ResourceId &&
            mapping.Target.EndpointName == entry.Context.Mapping.Target.EndpointName &&
            mapping.Source.EndpointName == entry.Context.Mapping.Source.EndpointName);
    }

    private static string Key(string network, string mapping) => $"{network.Length}:{network}{mapping}";
}
