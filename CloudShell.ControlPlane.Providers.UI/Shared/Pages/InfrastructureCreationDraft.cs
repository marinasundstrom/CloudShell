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
    public string MappingProviderId { get; set; } = "";

    public static bool IsSupported(string type) => type is "application.executable" or
        "cloudshell.identity-provisioning" or "configuration.host" or "cloudshell.virtualNetwork" or
        "cloudshell.hostNetworking.local" or "cloudshell.hostNetworking.macos" or "storage.volume";
    public static bool IsMappingProvider(Resource resource) => resource.HasCapability(
        CloudShell.Abstractions.ResourceManager.ResourceCapabilityIds.NetworkingEndpointMapper);
    public string? ValidateBasics() => string.IsNullOrWhiteSpace(Name) ? "Name is required." : Group.Validate();
    public string? ValidateConfiguration(string type, IReadOnlyList<Resource> resources)
    {
        if (!IsSupported(type)) return "This resource type does not support this creation flow.";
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
}
