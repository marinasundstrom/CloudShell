using System.Collections.Concurrent;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.Hosting;
using GraphResource = CloudShell.ResourceModel.ResourceState;

namespace CloudShell.ControlPlane.Providers;

/// <summary>Owns sessions for mappings explicitly reconciled through the network resource.</summary>
public sealed class DevTunnelEndpointMappingProvisioner(
    IEndpointTunnelRuntime runtime,
    ResourceGraphModel graph) : BackgroundService, IResourceEndpointMappingProvisioner, IResourceEndpointMappingObservationSource
{
    private sealed record Entry(ResourceEndpointMappingProvisioningContext Context, Uri Target, bool Anonymous, IEndpointTunnelSession Session);
    private readonly ConcurrentDictionary<string, Entry> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private bool _stopped;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool CanProvisionEndpointMapping(ResourceEndpointMappingProvisioningContext context) =>
        context.ProviderResource.TypeId == DevTunnelResourceTypeProvider.ResourceTypeId.ToString();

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
        var anonymous = context.ProviderResource.ResourceAttributes.TryGetValue(
            DevTunnelResourceTypeProvider.Attributes.AllowAnonymous.ToString(), out var value) && bool.TryParse(value, out var enabled) && enabled;
        var key = Key(context.NetworkResource.Id, context.Mapping.Id);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_stopped) throw new InvalidOperationException("The tunnel host is stopping.");
            if (_sessions.TryGetValue(key, out var current))
            {
                if (current.Target == target && current.Anonymous == anonymous &&
                    current.Context.Mapping == context.Mapping && current.Session.IsRunning)
                    return ResourceProcedureResult.Completed("Tunnel endpoint is already hosted.");
                _sessions.TryRemove(key, out _);
                await current.Session.DisposeAsync();
            }
            var session = await runtime.StartAsync(target, anonymous, cancellationToken);
            var publicAddress = session.PublicAddress;
            if (!session.IsRunning || !publicAddress.IsAbsoluteUri || publicAddress.Scheme != "https" ||
                publicAddress.UserInfo.Length != 0 || publicAddress.Query.Length != 0 || publicAddress.Fragment.Length != 0)
            {
                await session.DisposeAsync();
                throw new InvalidOperationException("The tunnel runtime did not return a usable HTTPS endpoint.");
            }
            _sessions[key] = new(context, target, anonymous, session);
            return ResourceProcedureResult.Completed("Tunnel endpoint is hosted. Restart consumers to refresh startup discovery configuration.");
        }
        finally { _gate.Release(); }
    }

    public IReadOnlyList<ResourceEndpointNetworkMapping> GetEndpointMappings()
    {
        return _sessions.Values.Where(entry => entry.Session.IsRunning).Select(entry =>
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
                        if (entry.Session.IsRunning && IsStillConfigured(entry, resources)) continue;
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
            await _gate.WaitAsync();
            try
            {
                _stopped = true;
                var sessions = _sessions.Values.ToArray();
                _sessions.Clear();
                await Task.WhenAll(sessions.Select(entry => entry.Session.DisposeAsync().AsTask()));
            }
            finally { _gate.Release(); }
        }
    }

    private static bool IsStillConfigured(Entry entry, IReadOnlyDictionary<string, GraphResource> resources)
    {
        if (!resources.TryGetValue(entry.Context.ProviderResource.Id, out var provider) ||
            !resources.TryGetValue(entry.Context.NetworkResource.Id, out var network) ||
            !resources.ContainsKey(entry.Context.TargetResource.Id)) return false;
        if (provider.TypeId != DevTunnelResourceTypeProvider.ResourceTypeId) return false;
        var endpoints = network.ResourceAttributeValues.GetObject<NetworkingEndpointValue[]>(
            VirtualNetworkResourceTypeProvider.Attributes.Endpoints) ?? [];
        if (!endpoints.Any(endpoint => endpoint.Name == entry.Context.Mapping.Source.EndpointName &&
            string.Equals(endpoint.Protocol, "https", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(endpoint.Exposure, "Public", StringComparison.OrdinalIgnoreCase))) return false;
        var anonymous = provider.ResourceAttributeValues.TryGetValue(DevTunnelResourceTypeProvider.Attributes.AllowAnonymous, out var value) &&
            value.TryGetScalarString(out var text) && bool.TryParse(text, out var enabled) && enabled;
        if (anonymous != entry.Anonymous) return false;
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
