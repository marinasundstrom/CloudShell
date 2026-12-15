namespace CloudShell.ControlPlane.Providers;

public sealed record EndpointExposureHandle(
    NetworkingEndpointReferenceValue Target,
    IResourceDefinitionBuilder Network,
    string MappingId);

public static class EndpointExposureBuilder
{
    public static EndpointExposureHandle ExposeEndpoint(
        this VirtualNetworkResourceDefinitionBuilder network,
        string name,
        IResourceDefinitionBuilder target,
        string endpointName,
        IResourceDefinitionBuilder provider)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var reference = NetworkingEndpointReferenceValue.ForResource(target, endpointName);
        network.AddEndpoint(name, "https", targetPort: null, exposure: "Public");
        var source = NetworkingEndpointReferenceValue.ForResource(network, name);
        var mappingId = $"{network.EffectiveResourceId}:exposure:{name}";
        network.MapEndpoint(source, reference, provider, mappingId, name);
        return new(reference, network, mappingId);
    }

    public static TBuilder WithEndpointReference<TBuilder>(this TBuilder builder, EndpointExposureHandle exposure, string alias)
        where TBuilder : IResourceDefinitionAttributeBuilder =>
        builder.WithEndpointReference(exposure.Target, exposure.Network, exposure.MappingId, alias);
}
