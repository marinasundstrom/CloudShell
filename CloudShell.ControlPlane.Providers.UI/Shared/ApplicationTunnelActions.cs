using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Providers.UI.Shared;

public static class ApplicationTunnelActions
{
    public static bool IsSupported(ResourceDefinitionSchemaCatalogSnapshot schema) => schema.ResourceTypes.Any(type =>
        string.Equals(type.TypeId.ToString(), "cloudshell.networking.devTunnel", StringComparison.OrdinalIgnoreCase));

    public static IReadOnlyList<ResourceEndpoint> UnconfiguredEndpoints(Resource application, IReadOnlyList<Resource> resources)
    {
        var providers = resources.Where(resource => resource.EffectiveTypeId == "cloudshell.networking.devTunnel" ||
            resource.HasCapability("networking.developmentTunnel")).Select(resource => resource.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var configured = resources.SelectMany(resource => resource.ResourceEndpointMappings)
            .Where(mapping => mapping.Target.ResourceId.Equals(application.Id, StringComparison.OrdinalIgnoreCase) &&
                mapping.ProviderResourceId is not null && providers.Contains(mapping.ProviderResourceId))
            .Select(mapping => mapping.Target.EndpointName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return application.Endpoints.Where(endpoint => endpoint.Protocol.ToLowerInvariant() is "http" or "https")
            .Where(endpoint => !configured.Contains(endpoint.Name)).ToArray();
    }
}
