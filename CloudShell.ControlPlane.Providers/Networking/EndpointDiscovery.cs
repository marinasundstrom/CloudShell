using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Providers;

public sealed record EndpointDiscoveryReference(
    string Alias,
    NetworkingEndpointReferenceValue Target,
    ResourceReference Network,
    string MappingId);

public static class EndpointDiscovery
{
    public static readonly ResourceAttributeId References = "discovery.endpointReferences";
    public static readonly ResourceAttributeValueShapeId ShapeId = "networking.discoveryReference";
    public static ResourceAttributeDefinition AttributeDefinition { get; } =
        ResourceAttributeDefinition.Collection(
            itemType: ResourceAttributeValueType.ComplexType, itemShapeId: ShapeId);

    public static TBuilder WithEndpointReference<TBuilder>(
        this TBuilder builder,
        NetworkingEndpointReferenceValue target,
        IResourceDefinitionBuilder network,
        string mappingId,
        string alias)
        where TBuilder : IResourceDefinitionAttributeBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(network);
        ArgumentException.ThrowIfNullOrWhiteSpace(mappingId);
        if (!IsValidAlias(alias))
            throw new ArgumentException("Discovery aliases use ASCII letters, digits, and single hyphens.", nameof(alias));
        var references = new ResourceAttributeValueMap(builder.AttributeValues).GetObject<EndpointDiscoveryReference[]>(References) ?? [];
        if (references.Any(reference => string.Equals(reference.Alias, alias, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Discovery alias is already configured.", nameof(alias));
        builder.SetAttribute(References, ResourceAttributeValue.FromObject(references.Append(new(
            alias, target, ResourceReference.ReferenceResourceId(network.EffectiveResourceId), mappingId)).ToArray()));
        return builder;
    }

    public static bool IsValidAlias(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 63 &&
        char.IsAsciiLetterOrDigit(value[0]) && char.IsAsciiLetterOrDigit(value[^1]) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') && !value.Contains("--");

    public static void AddVariables(
        Resource resource,
        Dictionary<string, string> variables,
        IEnumerable<IResourceEndpointMappingObservationSource>? sources)
    {
        var references = resource.Attributes.GetObject<EndpointDiscoveryReference[]>(References) ?? [];
        if (references.Length == 0) return;
        var observations = sources?.SelectMany(source => source.GetEndpointMappings()).ToArray() ?? [];
        foreach (var reference in references)
        {
            if (!IsValidAlias(reference.Alias) || reference.Target is null ||
                !reference.Target.Resource.TryGetResourceId(out var targetId) ||
                reference.Network?.TryGetResourceId(out var networkId) != true)
                throw new InvalidOperationException("Invalid endpoint discovery reference.");
            var result = ResourceEndpointSelectionResolver.Resolve(new(
                new(targetId, reference.Target.EndpointName), networkId, reference.MappingId), observations);
            if (result.Mapping is not { } mapping)
                throw new InvalidOperationException(result.Reason);
            var uri = new Uri(mapping.Address);
            // Explicit aliases are separate from automatic resource/protocol aliases.
            var key = $"services__{reference.Alias.ToLowerInvariant()}__{uri.Scheme}__0";
            if (!variables.TryAdd(key, mapping.Address))
                throw new InvalidOperationException("Endpoint discovery alias conflicts with another reference.");
        }
    }
}
