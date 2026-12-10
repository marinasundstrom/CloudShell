namespace CloudShell.ControlPlane.Providers;

public sealed class DevTunnelResourceDefinitionBuilder(string name, string providerId = DevTunnelResourceTypeProvider.ProviderId) : ResourceDefinitionBuilder<DevTunnelResourceDefinitionBuilder>(name)
{
    private readonly List<NetworkingEndpointMappingValue> _mappings = [];
    protected override ResourceTypeId TypeId => DevTunnelResourceTypeProvider.ResourceTypeId;
    protected override string ProviderId { get; } = !string.IsNullOrWhiteSpace(providerId)
        ? providerId.Trim() : throw new ArgumentException("A tunnel provider ID is required.", nameof(providerId));
    /// <summary>Exposes an application endpoint through this tunnel network.</summary>
    public DevTunnelResourceDefinitionBuilder ExposeEndpoint(string resourceId, string endpointName, string? name = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointName);
        if (string.Equals(resourceId, EffectiveResourceId, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A tunnel must target another resource.", nameof(resourceId));
        if (!Dependencies.Any(reference => reference.TryGetDependsOnResourceId(out var dependencyId) &&
            string.Equals(dependencyId, resourceId, StringComparison.OrdinalIgnoreCase)))
            DependsOn(resourceId);
        var existing = _mappings.FirstOrDefault(mapping => mapping.Target.Resource.Value == resourceId && mapping.Target.EndpointName == endpointName);
        var endpoint = name ?? existing?.Source.EndpointName ?? NextExposureName();
        if (string.IsNullOrWhiteSpace(endpoint) || endpoint.Any(char.IsWhiteSpace))
            throw new ArgumentException("An exposure name must be nonempty and contain no whitespace.", nameof(name));
        var network = ResourceReference.ReferenceResourceId(EffectiveResourceId, ResourceTypeId);
        _mappings.RemoveAll(mapping => mapping.Source.EndpointName == endpoint);
        _mappings.Add(new(new(network, endpoint), NetworkingEndpointReferenceValue.ForResource(resourceId, endpointName),
            $"{EffectiveResourceId}:exposure:{endpoint}", endpoint, network, network));
        SetObjectAttribute(VirtualNetworkResourceTypeProvider.Attributes.Endpoints,
            _mappings.Select(mapping => new NetworkingEndpointValue(mapping.Source.EndpointName, "https", Exposure: "Public")).ToArray());
        SetObjectAttribute(VirtualNetworkResourceTypeProvider.Attributes.EndpointMappings, _mappings.ToArray());
        return this;
    }

    private string NextExposureName()
    {
        var index = 1;
        var candidate = "public";
        while (_mappings.Any(mapping => string.Equals(mapping.Source.EndpointName, candidate, StringComparison.OrdinalIgnoreCase)))
            candidate = $"public-{++index}";
        return candidate;
    }

    public EndpointExposureHandle ExposeEndpoint(IResourceDefinitionBuilder resource, string endpointName, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ExposeEndpoint(resource.EffectiveResourceId, endpointName, name);
        return new(NetworkingEndpointReferenceValue.ForResource(resource, endpointName), this, _mappings.Last().Id!);
    }
    public DevTunnelResourceDefinitionBuilder WithTemporaryUrl() =>
        SetScalarAttribute("tunnel.urlMode", "temporary").RemoveAttribute("tunnel.reservationId");
    public DevTunnelResourceDefinitionBuilder WithReservedUrl(string reservationId)
    {
        var configuration = new EndpointTunnelConfiguration("reserved", reservationId);
        if (configuration.Validate() is { } error) throw new ArgumentException(error, nameof(reservationId));
        return SetScalarAttribute("tunnel.urlMode", "reserved").SetScalarAttribute("tunnel.reservationId", reservationId);
    }
    public DevTunnelResourceDefinitionBuilder WithRestrictedAccess() => SetScalarAttribute("tunnel.access", "restricted");
    public DevTunnelResourceDefinitionBuilder WithPublicAccess() => SetScalarAttribute("tunnel.access", "public");
    public DevTunnelResourceDefinitionBuilder WithAnonymousAccess(bool enabled = true) =>
        SetScalarAttribute(DevTunnelResourceTypeProvider.Attributes.AllowAnonymous, enabled)
            .SetScalarAttribute("tunnel.access", enabled ? "public" : "restricted");
}

public static class DevTunnelResourceDefinitionBuilderExtensions
{
    public static DevTunnelResourceDefinitionBuilder AddDevTunnels(this ResourceGraphBuilder graph, string name)
        => graph.AddDevelopmentTunnel(name, DevTunnelResourceTypeProvider.ProviderId);

    /// <summary>Declares a tunnel network using an explicitly selected provider implementation.</summary>
    public static DevTunnelResourceDefinitionBuilder AddDevelopmentTunnel(this ResourceGraphBuilder graph, string name, string providerId)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var builder = new DevTunnelResourceDefinitionBuilder(name, providerId);
        graph.AddResourceTypeDefinition(new DevTunnelResourceTypeProvider().TypeDefinition);
        graph.Add(builder);
        return builder;
    }
}
