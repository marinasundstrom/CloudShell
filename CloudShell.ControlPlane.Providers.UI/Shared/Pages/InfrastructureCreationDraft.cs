using CloudShell.Components;
using CloudShell.ResourceModel;
using Resource = CloudShell.Abstractions.ResourceManager.Resource;

namespace CloudShell.ControlPlane.Providers.UI.Shared.Pages;

/// <summary>Non-secret declaration inputs; runtime adapters remain owned by the Control Plane host.</summary>
public sealed class InfrastructureCreationDraft : CloudShell.Components.IResourceTagDraft
{
    public Dictionary<string, string> Tags { get; set; } = new();
    public string Name { get; set; } = "";
    public string GroupId { get; set; } = "";
    public ResourceRegistrationGroupDraft Group { get; set; } = new();
    public string ExecutablePath { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string IdentityProviderName { get; set; } = "";
    public string IdentityProviderId { get; set; } = "";
    public string IdentityProviderKind { get; set; } = "oidc";
    public string ConfigurationSource { get; set; } = "host";
    public bool StartTunnelAfterCreating { get; set; }
    public string TunnelUrlMode { get; set; } = "temporary";
    public string TunnelReservationId { get; set; } = "";
    public string TunnelAccess { get; set; } = "restricted";
    public string TunnelTargetId { get; set; } = "";
    public string TunnelEndpointName { get; set; } = "";
    public sealed class TunnelMappingDraft
    {
        public string TargetId { get; set; } = "";
        public string EndpointName { get; set; } = "";
    }
    public List<TunnelMappingDraft> AdditionalTunnelMappings { get; set; } = [];
    public string MappingProviderId { get; set; } = "";

    public static bool IsSupported(string type) => type is "application.executable" or
        "cloudshell.identity-provisioning" or "configuration.host" or "cloudshell.virtualNetwork" or
        "cloudshell.hostNetworking.local" or "cloudshell.hostNetworking.macos" or "storage.volume" or "cloudshell.networking.devTunnel";
    public static bool IsMappingProvider(Resource resource) => resource.HasCapability(
        CloudShell.Abstractions.ResourceManager.ResourceCapabilityIds.NetworkingEndpointMapper);
    public string? ValidateBasics() => string.IsNullOrWhiteSpace(Name) ? "Name is required." : Group.Validate();
    public string? ValidateConfiguration(string type, IReadOnlyList<Resource> resources)
    {
        if (!IsSupported(type)) return "This resource type does not support this creation flow.";
        if (type == "cloudshell.networking.devTunnel")
        {
            var configuration = new EndpointTunnelConfiguration(TunnelUrlMode,
                TunnelUrlMode == "reserved" ? TunnelReservationId : null, TunnelAccess);
            if (configuration.Validate() is { } error) return error;
            if (!resources.Any(resource => resource.Id == TunnelTargetId && resource.Endpoints.Any(endpoint =>
                endpoint.Name == TunnelEndpointName && endpoint.Protocol.ToLowerInvariant() is "http" or "https")))
                return "Select an available HTTP or HTTPS resource endpoint.";
            if (TunnelUrlMode == "reserved" && AdditionalTunnelMappings.Count > 0)
                return "Reserved tunnels currently support one mapping. Choose a temporary URL for multiple mappings.";
            var targets = new HashSet<(string, string)> { (TunnelTargetId, TunnelEndpointName) };
            foreach (var mapping in AdditionalTunnelMappings)
            {
                if (!resources.Any(resource => resource.Id == mapping.TargetId && resource.Endpoints.Any(endpoint =>
                    endpoint.Name == mapping.EndpointName && endpoint.Protocol.ToLowerInvariant() is "http" or "https")))
                    return "Select an available HTTP or HTTPS endpoint for every mapping.";
                if (!targets.Add((mapping.TargetId, mapping.EndpointName))) return "Each target endpoint can be mapped once per tunnel.";
            }
        }
        if (type == "application.executable")
        {
            if (string.IsNullOrWhiteSpace(ExecutablePath)) return "Executable path is required.";
            if (ExecutablePath.Any(char.IsControl) || WorkingDirectory.Any(char.IsControl))
                return "Paths must not contain control characters.";
        }
        if (type == "cloudshell.identity-provisioning")
        {
            if (string.IsNullOrWhiteSpace(IdentityProviderName)) return "Identity provider name is required.";
            if (string.IsNullOrWhiteSpace(IdentityProviderId) || IdentityProviderId.Any(char.IsWhiteSpace))
                return "Enter the configured identity provider ID without whitespace.";
            if (IdentityProviderKind is not ("oidc" or "managed" or "custom")) return "Choose an identity provider kind.";
        }
        if (type == "configuration.host" && string.IsNullOrWhiteSpace(ConfigurationSource)) return "Configuration source is required.";
        if (type == "cloudshell.virtualNetwork" && !string.IsNullOrWhiteSpace(MappingProviderId) &&
            !resources.Any(resource => resource.Id == MappingProviderId && IsMappingProvider(resource)))
            return "Select an available host networking resource, or choose a logical network without a mapper.";
        return null;
    }

    public ResourceTemplate BuildTemplate(string type, IReadOnlyList<Resource> resources)
    {
        var error = ValidateBasics() ?? ValidateConfiguration(type, resources);
        if (error is not null) throw new InvalidOperationException(error);
        if (type == "cloudshell.networking.devTunnel") return BuildTunnelTemplate();
        var attributes = new Dictionary<ResourceAttributeId, ResourceAttributeValue>();
        string provider;
        IReadOnlyList<ResourceReference>? dependencies = null;
        switch (type)
        {
            case "application.executable":
                provider = ExecutableApplicationResourceTypeProvider.ProviderId;
                attributes["path"] = ExecutablePath.Trim();
                attributes["command"] = ResourceAttributeValue.FromObject(new ExecutableApplicationConfiguration(
                    ExecutablePath.Trim(), null, string.IsNullOrWhiteSpace(WorkingDirectory) ? null : WorkingDirectory.Trim()));
                break;
            case "cloudshell.identity-provisioning":
                provider = IdentityProvisioningResourceTypeProvider.ProviderId;
                attributes["identity.provider"] = IdentityProviderName.Trim();
                attributes["identity.providerId"] = IdentityProviderId.Trim();
                attributes["identity.providerKind"] = IdentityProviderKind;
                break;
            case "configuration.host":
                provider = HostConfigurationSourceResourceTypeProvider.ProviderId;
                attributes["configuration.source"] = ConfigurationSource.Trim();
                break;
            case "cloudshell.virtualNetwork":
                provider = VirtualNetworkResourceTypeProvider.ProviderId;
                attributes["network.default"] = false;
                attributes["network.hostReadiness"] = "logicalOnly";
                if (!string.IsNullOrWhiteSpace(MappingProviderId))
                {
                    var mapper = resources.Single(resource => resource.Id == MappingProviderId);
                    attributes["network.mappingProviders"] = mapper.Id;
                    dependencies = [ResourceReference.DependsOnResourceId(mapper.Id, mapper.EffectiveTypeId)];
                }
                break;
            case "cloudshell.hostNetworking.local":
            case "cloudshell.hostNetworking.macos":
                provider = LocalHostNetworkResourceTypeProvider.ProviderId;
                attributes["network.hostReadiness"] = "unknown";
                attributes["host.os"] = type.EndsWith(".macos", StringComparison.Ordinal) ? "macos" : "cross-platform";
                attributes["networking.mode"] = "localProxy";
                break;
            default:
                provider = LocalVolumeResourceTypeProvider.ProviderId;
                attributes["storage.medium"] = "local";
                break;
        }
        var id = ResourceNameNormalizer.Normalize(Name, type);
        var definition = new ResourceDefinition(Name.Trim(), type, id, provider, Name.Trim(),
            DependsOn: dependencies, Attributes: new ResourceAttributeValueMap(attributes), Tags: Tags);
        return new ResourceTemplate($"create:{id}", [definition],
            Metadata: Group.CreateNew || string.IsNullOrWhiteSpace(GroupId) ? null :
                new Dictionary<string, string> { ["resourceGroup.id"] = GroupId });
    }
    private ResourceTemplate BuildTunnelTemplate()
    {
        var graph = new ResourceGraphBuilder();
        var provider = graph.AddDevTunnels(Name.Trim()).WithResourceId(ResourceNameNormalizer.Normalize(Name, "cloudshell.networking.devTunnel"));
        if (TunnelUrlMode == "reserved") provider.WithReservedUrl(TunnelReservationId);
        else provider.WithTemporaryUrl();
        if (TunnelAccess == "public") provider.WithPublicAccess(); else provider.WithRestrictedAccess();
        provider.ExposeEndpoint(TunnelTargetId, TunnelEndpointName);
        foreach (var mapping in AdditionalTunnelMappings) provider.ExposeEndpoint(mapping.TargetId, mapping.EndpointName);
        return graph.BuildTemplate("create:" + provider.EffectiveResourceId, metadata:
            Group.CreateNew || string.IsNullOrWhiteSpace(GroupId) ? null :
                new Dictionary<string, string> { ["resourceGroup.id"] = GroupId });
    }

}
