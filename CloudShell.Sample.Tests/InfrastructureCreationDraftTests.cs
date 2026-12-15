using System.Text.Json;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI.Shared.Pages;
using CloudShell.ResourceModel;
using Resource = CloudShell.Abstractions.ResourceManager.Resource;

namespace CloudShell.Sample.Tests;

public sealed class InfrastructureCreationDraftTests
{
    private static readonly Resource Mapper = new("mapper", "Local networking", "Network", "network", "local", null, [], "1", DateTimeOffset.UtcNow, [],
        TypeId: "cloudshell.hostNetworking.local", Capabilities: [new("networking.endpointMapper")]);
    private static readonly Resource[] Resources = [Mapper];
    public static IEnumerable<object[]> Types => new[]
    {
        "application.executable", "cloudshell.identity-provisioning", "configuration.host",
        "cloudshell.virtualNetwork", "cloudshell.hostNetworking.local", "cloudshell.hostNetworking.macos", "storage.volume"
    }.Select(type => new object[] { type });

    [Theory]
    [MemberData(nameof(Types))]
    public async Task RestoredDraftAndPreviewPreserveProviderDefinition(string type)
    {
        var draft = ValidDraft();
        var restored = JsonSerializer.Deserialize<InfrastructureCreationDraft>(JsonSerializer.Serialize(draft))!;
        Assert.Null(restored.ValidateBasics());
        Assert.Null(restored.ValidateConfiguration(type, Resources));
        var template = restored.BuildTemplate(type, Resources);
        var definition = Assert.Single(template.Resources);
        Assert.Equal($"{type}:review", definition.EffectiveResourceId);
        Assert.Equal("team", template.Metadata!["resourceGroup.id"]);
        var provider = Provider(type);
        var resolver = new ResourceResolver([new(provider.TypeDefinition.ClassId)], [provider.TypeDefinition]);
        var resource = resolver.Resolve(definition);
        Assert.DoesNotContain(resource.Diagnostics, diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error);
        Assert.False((await provider.ValidateAsync(resource, new ResourceProviderContext("test", "reviewer"))).HasErrors);
        foreach (var format in new[] { ResourceTemplateFormat.Yaml, ResourceTemplateFormat.Json })
        {
            var document = ResourceTemplateSerializer.SerializeTemplate(template, format);
            var parsed = ResourceTemplateSerializer.DeserializeTemplate(document, format,
                new ResourceTemplateSerializerOptions([provider.TypeDefinition]));
            var preview = Assert.Single(parsed.Resources);
            Assert.Equal(definition.EffectiveResourceId, preview.EffectiveResourceId);
            Assert.Equal(definition.TypeId, preview.TypeId);
            Assert.Equal(definition.StartupDependencyIds, preview.StartupDependencyIds);
            Assert.Equal(template.Metadata, parsed.Metadata);
            foreach (var attribute in definition.ResourceAttributes)
                Assert.True(preview.ResourceAttributes.ContainsKey(attribute.Key), $"Preview omitted {attribute.Key}");
        }
        if (type == "application.executable")
        {
            var command = resource.Attributes.GetObject<ExecutableApplicationConfiguration>("command")!;
            Assert.Equal("/opt/apps/service", command.Path);
            Assert.Equal("/opt/apps", command.WorkingDirectory);
            Assert.Null(command.Arguments);
        }
        if (type == "cloudshell.virtualNetwork") Assert.Equal("mapper", Assert.Single(definition.StartupDependencyIds));
        if (type.StartsWith("cloudshell.hostNetworking", StringComparison.Ordinal))
            Assert.Equal("unknown", definition.ResourceAttributes["network.hostReadiness"]);
        if (type == "configuration.host") Assert.False(definition.ResourceAttributes.ContainsKey("configuration.entries.count"));
    }

    [Fact]
    public void PreviewDoesNotResolveDeferredGroupAndReflectsEdits()
    {
        var draft = ValidDraft();
        draft.Group.CreateNew = true;
        draft.Group.Name = "New team";
        Assert.Null(draft.BuildTemplate("configuration.host", Resources).Metadata);
        Assert.True(draft.Group.CreateNew);
        Assert.Null(draft.Group.CreatedGroupId);
        draft.ConfigurationSource = "changed-source";
        Assert.Equal("changed-source", Assert.Single(draft.BuildTemplate("configuration.host", Resources).Resources).ResourceAttributes["configuration.source"]);
    }

    [Theory]
    [InlineData("application.executable")]
    [InlineData("cloudshell.identity-provisioning")]
    [InlineData("configuration.host")]
    public void CriticalValuesAreRequired(string type)
    {
        var draft = new InfrastructureCreationDraft { ConfigurationSource = "" };
        Assert.NotNull(draft.ValidateBasics());
        Assert.NotNull(draft.ValidateConfiguration(type, Resources));
        Assert.Throws<InvalidOperationException>(() => draft.BuildTemplate(type, Resources));
    }

    [Fact]
    public void MapperMustStillExistAndHaveTheRightType()
    {
        var draft = ValidDraft();
        Assert.NotNull(draft.ValidateConfiguration("cloudshell.virtualNetwork", []));
        Assert.NotNull(draft.ValidateConfiguration("cloudshell.virtualNetwork", [Mapper with { Capabilities = [] }]));
        Assert.Null(draft.ValidateConfiguration("cloudshell.virtualNetwork", [Mapper with { TypeId = "custom.networking" }]));
        draft.MappingProviderId = "";
        Assert.Null(draft.ValidateConfiguration("cloudshell.virtualNetwork", []));
        Assert.Empty(Assert.Single(draft.BuildTemplate("cloudshell.virtualNetwork", []).Resources).StartupDependencyIds);
    }

    [Fact]
    public void InvalidKindAndControlCharactersAreRejected()
    {
        var draft = ValidDraft();
        draft.IdentityProviderKind = "unknown";
        Assert.NotNull(draft.ValidateConfiguration("cloudshell.identity-provisioning", Resources));
        draft.ExecutablePath = "/opt/apps/service\nother";
        Assert.NotNull(draft.ValidateConfiguration("application.executable", Resources));
        Assert.NotNull(draft.ValidateConfiguration("unsupported", Resources));
    }

    [Fact]
    public void TunnelDraftPreservesChoicesAndCreatesNetworkMapping()
    {
        var target = Mapper with { Id = "cloudshell:webui", Endpoints = [new("webui", "http", TargetPort: 5000)] };
        var draft = new InfrastructureCreationDraft
        {
            Name = "remote", TunnelTargetId = target.Id, TunnelEndpointName = "webui",
            TunnelUrlMode = "reserved", TunnelReservationId = "my-shell.euw", TunnelAccess = "restricted"
        };
        var template = draft.BuildTemplate("cloudshell.networking.devTunnel", [target]);
        var provider = template.Resources.Single(resource => resource.TypeId == DevTunnelResourceTypeProvider.ResourceTypeId);
        Assert.Equal("reserved", provider.ResourceAttributes["tunnel.urlMode"]);
        Assert.Equal("my-shell.euw", provider.ResourceAttributes["tunnel.reservationId"]);
        Assert.Equal("restricted", provider.ResourceAttributes["tunnel.access"]);
        var network = Assert.Single(template.Resources);
        Assert.Equal(DevTunnelResourceTypeProvider.ResourceTypeId, network.TypeId);
        var mapping = Assert.Single(network.Attributes!.GetObject<NetworkingEndpointMappingValue[]>("network.endpointMappings")!);
        Assert.Equal(target.Id, mapping.Target.Resource.Value);
        Assert.Equal(network.EffectiveResourceId, mapping.Network!.Value);
        Assert.Equal(network.EffectiveResourceId, mapping.Provider!.Value);
        draft.TunnelEndpointName = "missing";
        Assert.NotNull(draft.ValidateConfiguration("cloudshell.networking.devTunnel", [target]));
    }

    [Fact]
    public void MultipleTunnelMappingsSurviveDraftRestoreAndRejectDuplicatesOrReservedMode()
    {
        var first = Mapper with { Id = "app:first", Endpoints = [new("http", "http", TargetPort: 5000)] };
        var second = first with { Id = "app:second" };
        var draft = new InfrastructureCreationDraft { Name = "sharing", TunnelTargetId = first.Id, TunnelEndpointName = "http" };
        draft.AdditionalTunnelMappings.Add(new() { TargetId = second.Id, EndpointName = "http" });
        draft = JsonSerializer.Deserialize<InfrastructureCreationDraft>(JsonSerializer.Serialize(draft))!;
        Assert.Null(draft.ValidateConfiguration("cloudshell.networking.devTunnel", [first, second]));
        var definition = Assert.Single(draft.BuildTemplate("cloudshell.networking.devTunnel", [first, second]).Resources);
        Assert.Equal(2, definition.Attributes!.GetObject<NetworkingEndpointMappingValue[]>("network.endpointMappings")!.Length);
        draft.TunnelUrlMode = "reserved"; draft.TunnelReservationId = "sharing.euw";
        Assert.Contains("one mapping", draft.ValidateConfiguration("cloudshell.networking.devTunnel", [first, second]));
        draft.TunnelUrlMode = "temporary";
        draft.AdditionalTunnelMappings[0].TargetId = first.Id;
        Assert.Contains("once", draft.ValidateConfiguration("cloudshell.networking.devTunnel", [first, second]));
    }

    private static InfrastructureCreationDraft ValidDraft() => new()
    {
        Name = "review", GroupId = "team", ExecutablePath = "/opt/apps/service", WorkingDirectory = "/opt/apps",
        IdentityProviderName = "Team", IdentityProviderId = "identity:team", ConfigurationSource = "host",
        MappingProviderId = Mapper.Id
    };
    private static IResourceTypeProvider Provider(string type) => type switch
    {
        "application.executable" => new ExecutableApplicationResourceTypeProvider(),
        "cloudshell.identity-provisioning" => new IdentityProvisioningResourceTypeProvider(),
        "configuration.host" => new HostConfigurationSourceResourceTypeProvider(),
        "cloudshell.virtualNetwork" => new VirtualNetworkResourceTypeProvider(),
        "cloudshell.hostNetworking.local" => new LocalHostNetworkResourceTypeProvider(),
        "cloudshell.hostNetworking.macos" => new MacOSHostNetworkResourceTypeProvider(),
        _ => new LocalVolumeResourceTypeProvider()
    };
}
