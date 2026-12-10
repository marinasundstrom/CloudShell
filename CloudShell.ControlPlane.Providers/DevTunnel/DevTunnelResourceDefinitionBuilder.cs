namespace CloudShell.ControlPlane.Providers;

public sealed class DevTunnelResourceDefinitionBuilder(string name, string providerId = DevTunnelResourceTypeProvider.ProviderId) : ResourceDefinitionBuilder<DevTunnelResourceDefinitionBuilder>(name)
{
    protected override ResourceTypeId TypeId => DevTunnelResourceTypeProvider.ResourceTypeId;
    protected override string ProviderId { get; } = !string.IsNullOrWhiteSpace(providerId)
        ? providerId.Trim() : throw new ArgumentException("A tunnel provider ID is required.", nameof(providerId));
    /// <summary>Exposes an application endpoint through this tunnel network.</summary>
    public DevTunnelResourceDefinitionBuilder ExposeEndpoint(string resourceId, string endpointName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointName);
        if (string.Equals(resourceId, EffectiveResourceId, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A tunnel must target another resource.", nameof(resourceId));
        if (!Dependencies.Any(reference => reference.TryGetDependsOnResourceId(out var dependencyId) &&
            string.Equals(dependencyId, resourceId, StringComparison.OrdinalIgnoreCase)))
            DependsOn(resourceId);
        var network = ResourceReference.ReferenceResourceId(EffectiveResourceId, ResourceTypeId);
        SetObjectAttribute(VirtualNetworkResourceTypeProvider.Attributes.Endpoints,
            new[] { new NetworkingEndpointValue("public", "https", Exposure: "Public") });
        SetObjectAttribute(VirtualNetworkResourceTypeProvider.Attributes.EndpointMappings,
            new[] { new NetworkingEndpointMappingValue(
                new(network, "public"),
                NetworkingEndpointReferenceValue.ForResource(resourceId, endpointName),
                $"{EffectiveResourceId}:exposure:public", Name, network, network) });
        return this;
    }

    public EndpointExposureHandle ExposeEndpoint(IResourceDefinitionBuilder resource, string endpointName)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ExposeEndpoint(resource.EffectiveResourceId, endpointName);
        return new(NetworkingEndpointReferenceValue.ForResource(resource, endpointName), this, $"{EffectiveResourceId}:exposure:public");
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
