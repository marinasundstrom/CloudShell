using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ResourceModel.Tests;

public sealed class ResourceGraphBuilderTests
{
    [Fact]
    public async Task BlobContainerReferenceProvidesDiscoveryWithoutCredentials()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddStorageResourceType();
        services.AddJavaScriptAppResourceType();
        services.AddResourceModelGraphServices();
        using var provider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var container = graph.AddBlobContainer("orders", "https://storage.example.test");
        graph.AddJavaScriptApp("frontend", "src/frontend").WithReference(container);
        var result = await provider.GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(graph.BuildTemplate("files", environmentId: "local"),
                new ResourceGraphCommitContext(PrincipalId: "developer", Timestamp: DateTimeOffset.UtcNow));
        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(d => d.Message)));
        var model = provider.GetRequiredService<ResourceGraphModel>();
        var resource = provider.GetRequiredService<ResourceResolver>().Resolve(
            model.GetSnapshot().Resources.Single(r => r.Name == "frontend"));
        var variables = await new JavaScriptAppServiceDiscoveryEnvironmentResolver(model).ResolveAsync(resource);
        Assert.Equal("https://storage.example.test", variables["CLOUDSHELL_BLOB_ORDERS_ENDPOINT"]);
        Assert.Equal("orders", variables["CLOUDSHELL_BLOB_ORDERS_CONTAINER"]);
        Assert.DoesNotContain(variables.Keys, key => key.Contains("TOKEN", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("orders", "https://storage.example.test", true)]
    [InlineData("orders", "http://127.0.0.1:5088", true)]
    [InlineData("Orders", "https://storage.example.test", false)]
    [InlineData("orders", "https://user@storage.example.test", false)]
    [InlineData("orders", "https://storage.example.test/?token=bad", false)]
    [InlineData("orders", "http://storage.example.test", false)]
    public async Task BlobContainerRegistersOnlySafeReferences(string name, string endpoint, bool valid)
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddStorageResourceType();
        services.AddResourceModelGraphServices();
        using var provider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var container = graph.AddBlobContainer(name, endpoint);
        var template = ResourceTemplateSerializer.DeserializeTemplate(ResourceTemplateSerializer.SerializeTemplate(
            graph.BuildTemplate("files", environmentId: "local"), ResourceTemplateFormat.Yaml));
        var result = await provider.GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(template, new ResourceGraphCommitContext(PrincipalId: "developer", Timestamp: DateTimeOffset.UtcNow));
        Assert.Equal(valid, result.IsCommitted);
        Assert.Equal(!valid, result.HasErrors);
        if (!valid) return;
        Assert.Equal($"cloudshell.blob-container:{name}", container.EffectiveResourceId);
        var state = Assert.Single(provider.GetRequiredService<ResourceGraphModel>().GetSnapshot().Resources);
        var resource = provider.GetRequiredService<ResourceResolver>().Resolve(state);
        var projection = provider.GetServices<IResourceModelResourceManagerEndpointProjectionProvider>()
            .OfType<BlobContainerResourceTypeProvider>().Single();
        var projected = ResourceModelResourceManagerMapper.ToResourceManagerResource(resource,
            new ResourceModelResourceManagerProjectionOptions(EndpointProjectionResolver: projection.GetEndpointProjection));
        Assert.Equal(CloudShell.Abstractions.ResourceManager.ResourceClass.Storage, projected.ResourceClass);
        Assert.Equal($"{endpoint}/api/storage/v1/containers/orders/blobs",
            Assert.Single(projected.ResourceEndpointNetworkMappings).Address);
    }

    [Fact]
    public void WithFileLogSource_AppendsResourceDeclaredFileSource()
    {
        var builder = new AspNetCoreProjectResourceDefinitionBuilder("api")
            .WithDefaultConsoleLogSource()
            .WithFileLogSource(
                "application-file",
                "Application file",
                "/var/log/sample/application.log",
                ResourceLogSourceDefinitionValues.JsonConsole);

        var definition = builder.Build();
        var sources = definition.ResourceAttributeValues
            .GetObject<ResourceLogSourceDefinitionSet>(ResourceLogSourceAttributeIds.LogSources)?
            .Sources;

        Assert.NotNull(sources);
        Assert.Collection(
            sources,
            source => Assert.Equal("console", source.Id),
            source =>
            {
                Assert.Equal("application-file", source.Id);
                Assert.Equal(ResourceLogSourceDefinitionValues.File, source.Kind);
                Assert.Equal(ResourceLogSourceDefinitionValues.FileStorage, source.Storage);
                Assert.Equal("/var/log/sample/application.log", source.Location);
                Assert.Contains(ResourceLogSourceDefinitionValues.Stream, source.Capabilities!);
                Assert.Contains(ResourceLogSourceDefinitionValues.StructuredFields, source.Capabilities!);
            });
    }

    [Fact]
    public void ResourceGraphBuilder_DefineResourcesGroupsResourceDeclarations()
    {
        var graph = new ResourceGraphBuilder()
            .DefineResources(resources =>
            {
                resources
                    .AddNetwork("app")
                    .WithDisplayName("App Network");
                resources
                    .AddConfigurationStore("settings")
                    .WithEndpoint("http://localhost:5101/api/configuration/stores/settings/settings");
            });

        var graphDefinition = graph.BuildGraph();

        Assert.Equal(2, graphDefinition.Resources.Count);
        Assert.Contains(graphDefinition.Resources, resource =>
            resource.TypeId == NetworkResourceTypeProvider.ResourceTypeId &&
            resource.DisplayName == "App Network");
        Assert.Contains(graphDefinition.Resources, resource =>
            resource.TypeId == ConfigurationStoreResourceTypeProvider.ResourceTypeId &&
            resource.EffectiveResourceId == "configuration.store:settings");
    }

    [Fact]
    public void ResourceGraphBuilder_BuildTemplateProjectsGraphIntoResourceTemplate()
    {
        var graph = new ResourceGraphBuilder()
            .DefineResources(resources =>
            {
                resources.AddNetwork("app");
            });

        var template = graph.BuildTemplate(
            "grouped",
            environmentId: "local",
            metadata: new Dictionary<string, string>
            {
                ["source"] = "test"
            });
        var definition = Assert.Single(template.Resources);

        Assert.Equal("grouped", template.Name);
        Assert.Equal("local", template.EnvironmentId);
        Assert.NotNull(template.Metadata);
        Assert.Equal("test", template.Metadata["source"]);
        Assert.Equal(NetworkResourceTypeProvider.ResourceTypeId, definition.TypeId);
        Assert.Equal("cloudshell.network:app", definition.EffectiveResourceId);
        Assert.Equal("cloudshell.network:app", definition.ResourceId);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildGraphAssignsResourceIdsByConvention()
    {
        var graph = new ResourceGraphBuilder()
            .DefineResources(resources =>
            {
                resources.AddNetwork("app");
            });

        var definition = Assert.Single(graph.BuildGraph().Resources);

        Assert.Equal("cloudshell.network:app", definition.ResourceId);
        Assert.Equal("cloudshell.network:app", definition.EffectiveResourceId);
    }

    [Fact]
    public void ResourceGraphBuilder_LazilyCreatesDefaultNetworkAndContainerHost()
    {
        var graph = new ResourceGraphBuilder();

        var network = graph.GetDefaultNetwork();
        var sameNetwork = graph.GetDefaultNetwork();
        var containerHost = graph.GetContainerHost();
        var sameContainerHost = graph.GetContainerHost();

        Assert.Same(network, sameNetwork);
        Assert.Same(containerHost, sameContainerHost);

        var definitions = graph.BuildGraph().Resources;
        var networkDefinition = Assert.Single(
            definitions,
            resource => resource.TypeId == NetworkResourceTypeProvider.ResourceTypeId);
        var containerHostDefinition = Assert.Single(
            definitions,
            resource => resource.TypeId == ContainerHostResourceTypeProvider.ResourceTypeId);

        Assert.Equal(NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId, networkDefinition.ResourceId);
        Assert.Equal("Host", networkDefinition.ResourceAttributeValues[
            NetworkResourceTypeProvider.Attributes.NetworkKind].StringValue);
        Assert.Equal(ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId, containerHostDefinition.ResourceId);
        Assert.Equal("Docker", containerHostDefinition.ResourceAttributeValues[
            ContainerHostResourceTypeProvider.Attributes.HostKind].StringValue);
        Assert.True(containerHostDefinition.ResourceAttributeValues[
            ContainerHostResourceTypeProvider.Attributes.IsDefault].BooleanValue);
    }

    [Theory]
    [InlineData(ContainerHostKind.Podman, "unix:///run/podman/podman.sock")]
    [InlineData(ContainerHostKind.AppleContainer, "local://apple-container")]
    [InlineData(ContainerHostKind.WslContainer, "local://wsl-container")]
    public void ContainerHostBuilder_AuthorsProviderNeutralLocalRuntimes(
        ContainerHostKind kind,
        string expectedEndpoint)
    {
        var graph = new ResourceGraphBuilder();
        var host = graph.AddContainerHost("local");
        switch (kind)
        {
            case ContainerHostKind.Podman:
                host.UsePodman();
                break;
            case ContainerHostKind.AppleContainer:
                host.UseAppleContainer();
                break;
            case ContainerHostKind.WslContainer:
                host.UseWslContainer();
                break;
        }

        var definition = Assert.Single(graph.BuildGraph().Resources);

        Assert.Equal(kind.ToString(), definition.ResourceAttributeValues[
            ContainerHostResourceTypeProvider.Attributes.HostKind].StringValue);
        Assert.Equal(expectedEndpoint, definition.ResourceAttributeValues[
            ContainerHostResourceTypeProvider.Attributes.Endpoint].StringValue);
        Assert.True(definition.ResourceAttributeValues[
            ContainerHostResourceTypeProvider.Attributes.IsDefault].BooleanValue);
    }

    [Fact]
    public void ResourceGraphBuilder_AddRejectsDuplicateResourceIds()
    {
        var graph = new ResourceGraphBuilder();
        graph.GetDefaultNetwork();

        var duplicate = new NetworkResourceDefinitionBuilder("host-copy")
            .WithResourceId(NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId);

        var exception = Assert.Throws<InvalidOperationException>(() => graph.Add(duplicate));
        Assert.Contains(
            NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId,
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildGraphRejectsDuplicatesCreatedByDecorators()
    {
        var graph = new ResourceGraphBuilder();
        graph.AddContainerApplication("frontend");
        graph
            .AddJavaScriptApp("frontend", "src/frontend")
            .AsContainerApp(dockerfile: "Dockerfile");

        var exception = Assert.Throws<InvalidOperationException>(() => graph.BuildGraph());

        Assert.Contains(
            "application.container-app:frontend",
            exception.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildsContainerApplicationEnvironmentVariablesAsAttributes()
    {
        var graph = new ResourceGraphBuilder()
            .DefineResources(resources =>
            {
                resources
                    .AddContainerApplication("api")
                    .WithProjectPath("src/api.csproj")
                    .WithEnvironmentVariable("Sample__Mode", "Development");
            });

        var definition = Assert.Single(
            graph.BuildGraph().Resources,
            resource => resource.TypeId == ContainerApplicationResourceTypeProvider.ResourceTypeId);
        var variables = definition.ResourceAttributeValues
            .GetObject<Dictionary<string, ResourceEnvironmentVariableValue>>(
                EnvironmentVariablesCapabilityProvider.AttributeId);

        Assert.NotNull(variables);
        Assert.True(variables.TryGetValue("Sample__Mode", out var variable));
        Assert.Equal("Development", variable.Value);
    }

    [Fact]
    public void ResourceGraphBuilder_CreateSchemaCatalogIncludesCapabilityAttributes()
    {
        var graph = new ResourceGraphBuilder()
            .DefineResources(resources =>
            {
                resources
                    .AddContainerApplication("api")
                    .WithProjectPath("src/api.csproj")
                    .WithEnvironmentVariable("Sample__Mode", "Development");
            });
        var options = new ResourceTemplateSerializerOptions(graph.CreateSchemaCatalog());

        var yaml = ResourceTemplateSerializer.SerializeTemplate(
            graph.BuildTemplate("app"),
            ResourceTemplateFormat.Yaml,
            options);

        Assert.Contains("environmentVariables:", yaml);
        Assert.DoesNotContain("attributes:", yaml);
        Assert.DoesNotContain("environment:", yaml);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildsConfigurationStoreSettingsAsAttributes()
    {
        var graph = new ResourceGraphBuilder()
            .DefineResources(resources =>
            {
                resources
                    .AddConfigurationStore("settings")
                    .WithSeed(seed => seed.Setting("Api:BaseUrl", "http://localhost:5000"));
            });

        var definition = Assert.Single(graph.BuildGraph().Resources);
        var setting = Assert.Single(definition.ResourceAttributeValues.GetObject<ConfigurationStoreSeedSetting[]>(
            ConfigurationStoreResourceTypeProvider.Attributes.Settings) ?? []);

        Assert.Equal("Api:BaseUrl", setting.Name);
        Assert.Equal("http://localhost:5000", setting.Value);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildsDeviceRegistryTrustAndEnrollmentPolicyAsAttributes()
    {
        var graph = new ResourceGraphBuilder()
            .DefineResources(resources =>
            {
                var vault = resources
                    .AddSecretsVault("vault")
                    .WithSeed(seed => seed.Certificate("factory-ca", "certificate"));

                resources
                    .AddDeviceRegistry("devices")
                    .WithMqttEndpoint("mqtt://localhost:7154")
                    .WithHeartbeatStaleAfter(TimeSpan.FromMinutes(5))
                    .TrustCertificate(vault.Certificate("factory-ca"))
                    .UseEnrollmentPolicy(policy =>
                    {
                        policy.AllowSubjectPrefix("device/");
                        policy.RequireClaim("manufacturer", "acme");
                    });
            });

        var definition = Assert.Single(
            graph.BuildGraph().Resources,
            resource => resource.TypeId == DeviceRegistryResourceTypeProvider.ResourceTypeId);
        var certificate = Assert.Single(definition.ResourceAttributeValues
            .GetObject<ResourceCertificateReference[]>(
                DeviceRegistryResourceTypeProvider.Attributes.TrustedCertificates) ?? []);
        var prefix = Assert.Single(definition.ResourceAttributeValues
            .GetObject<string[]>(
                DeviceRegistryResourceTypeProvider.Attributes.AllowedSubjectPrefixes) ?? []);
        var claim = Assert.Single(definition.ResourceAttributeValues
            .GetObject<DeviceEnrollmentRequiredClaim[]>(
                DeviceRegistryResourceTypeProvider.Attributes.RequiredClaims) ?? []);
        var dependency = Assert.Single(definition.StartupDependencies);

        Assert.Equal("secrets.vault:vault", certificate.VaultResourceId);
        Assert.Equal("factory-ca", certificate.Name);
        Assert.Equal("device/", prefix);
        Assert.Equal(
            300,
            definition.ResourceAttributeValues[
                DeviceRegistryResourceTypeProvider.Attributes.HeartbeatStaleAfterSeconds].IntegerValue);
        Assert.Equal(
            "mqtt://localhost:7154",
            definition.ResourceAttributes[DeviceRegistryResourceTypeProvider.Attributes.MqttEndpoint]);
        Assert.Equal("manufacturer", claim.Name);
        Assert.Equal("acme", claim.Value);
        Assert.True(dependency.TryGetDependsOnResourceId(out var dependencyResourceId));
        Assert.Equal("secrets.vault:vault", dependencyResourceId);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildsDeviceRegistryEnrollmentProfileAsProvisioningPolicy()
    {
        var graph = new ResourceGraphBuilder()
            .DefineResources(resources =>
            {
                var settings = resources.AddConfigurationStore("device-settings");

                resources
                    .AddDeviceRegistry("devices")
                    .UseEnrollmentProfile(profile =>
                    {
                        profile
                            .AsIndividualEnrollment("device/test-pc")
                            .RequireClaim("manufacturer", "acme")
                            .GrantAccess(
                                settings,
                                ConfigurationStoreResourceOperationPermissions.ReadSettings);
                    });
            });

        var definition = Assert.Single(
            graph.BuildGraph().Resources,
            resource => resource.TypeId == DeviceRegistryResourceTypeProvider.ResourceTypeId);
        var profile = Assert.Single(definition.ResourceAttributeValues
            .GetObject<DeviceEnrollmentProfile[]>(
                DeviceRegistryResourceTypeProvider.Attributes.EnrollmentProfiles) ?? []);
        var subject = Assert.Single(profile.Policy.Subjects);
        var claim = Assert.Single(profile.Policy.RequiredClaims);
        var grant = Assert.Single(profile.PermissionGrants);

        Assert.Equal("default", profile.Name);
        Assert.Equal(DeviceEnrollmentProfileKinds.Individual, profile.Kind);
        Assert.Equal("device/test-pc", subject);
        Assert.Equal("manufacturer", claim.Name);
        Assert.Equal("acme", claim.Value);
        Assert.Equal("configuration.store:device-settings", grant.TargetResourceId);
        Assert.Equal(ConfigurationStoreResourceOperationPermissions.ReadSettings, grant.Permission);
    }

    [Fact]
    public void ResourceGraphBuilder_UsesConfiguredResourceIdConventionForReferences()
    {
        var graph = new ResourceGraphBuilder(new TestResourceIdConvention("host"))
            .DefineResources(resources =>
            {
                var docker = resources.AddDockerHost("sample");
                resources
                    .AddContainerApplication("api")
                    .UseDockerHost(docker);
            });

        var definitions = graph.BuildGraph().Resources;
        var dockerDefinition = Assert.Single(
            definitions,
            resource => resource.TypeId == DockerHostResourceTypeProvider.ResourceTypeId);
        var appDefinition = Assert.Single(
            definitions,
            resource => resource.TypeId == ContainerApplicationResourceTypeProvider.ResourceTypeId);

        Assert.Equal("host/docker.host/sample", dockerDefinition.ResourceId);
        Assert.Equal("host/application.container-app/api", appDefinition.ResourceId);

        var dependency = Assert.Single(appDefinition.StartupDependencies);
        Assert.True(dependency.TryGetDependsOnResourceId(out var dependencyResourceId));
        Assert.Equal(dockerDefinition.ResourceId, dependencyResourceId);
    }

    [Fact]
    public async Task Host_DefineResourcesRegistersImplicitInitialGraph()
    {
        var services = new ServiceCollection();
        services
            .AddCloudShellControlPlane()
            .DefineResources(resources =>
            {
                resources.AddNetwork("app");
            });
        using var serviceProvider = services.BuildServiceProvider();

        var snapshot = await serviceProvider
            .GetRequiredService<ResourceGraphModel>()
            .GetSnapshotAsync();
        var resource = Assert.Single(snapshot.Resources);

        Assert.Equal(NetworkResourceTypeProvider.ResourceTypeId, resource.TypeId);
        Assert.Equal("cloudshell.network:app", resource.EffectiveResourceId);
    }

    [Fact]
    public void Host_DefineResourcesRegistersResourceManagerDeclarations()
    {
        var identityProvider = new ResourceIdentityProviderDefinition(
            "identity:development",
            "Development identity",
            ResourceIdentityProviderKind.BuiltIn,
            new Dictionary<string, string>());
        var services = new ServiceCollection();
        services
            .AddCloudShellControlPlane()
            .AddIdentityProvider(identityProvider, useAsDefault: true)
            .DefineResources(resources =>
            {
                var group = resources.AddResourceGroup("group:sample", "Sample");

                IResourceDefinitionBuilder app = null!;
                resources
                    .AddNetwork("app")
                    .WithResourceGroup(group)
                    .WithAutoStart(false)
                    .WithDependencyAutoStart(false)
                    .WithIdentity(identityProvider, identity =>
                    {
                        identity.Name = "app";
                        identity.Subject = "client:app";
                        identity.Scopes.Add("openid");
                    })
                    .ProvisionIdentityOnStartup();
                app = resources.AddNetwork("api");
                resources
                    .AddConfigurationStore("settings")
                    .Allow(app, "configuration.settings.read");
            });
        using var serviceProvider = services.BuildServiceProvider();
        var declarations = serviceProvider.GetRequiredService<ResourceDeclarationStore>();
        var declaration = Assert.Single(
            declarations.GetDeclarations(),
            declaration => declaration.ResourceId == "cloudshell.network:app");
        var graphDefinition = serviceProvider
            .GetRequiredService<ResourceGraphModel>()
            .GetSnapshot()
            .Resources
            .Select(resource => resource.ToDefinition())
            .ToArray();
        var appDefinition = Assert.Single(
            graphDefinition,
            resource => resource.EffectiveResourceId == "cloudshell.network:app");
        var settingsDefinition = Assert.Single(
            graphDefinition,
            resource => resource.EffectiveResourceId == "configuration.store:settings");
        var group = Assert.Single(declarations.GetResourceGroups());
        var provider = Assert.Single(declarations.GetIdentityProviders());
        var grant = Assert.Single(declarations.GetPermissionGrants());
        var identityAttribute = appDefinition.GetIdentityAttribute();
        var grantAttribute = Assert.Single(settingsDefinition.GetAccessGrantAttributes());

        Assert.Equal("group:sample", group.Id);
        Assert.Equal("identity:development", provider.Id);
        Assert.Equal(ResourceModelResourceProvider.DefaultProviderId, declaration.ProviderId);
        Assert.Equal("cloudshell.network:app", declaration.ResourceId);
        Assert.Equal("group:sample", declaration.ResourceGroupId);
        Assert.Equal("identity:development", declaration.IdentityBinding?.ProviderId);
        Assert.Equal("app", declaration.IdentityBinding?.Name);
        Assert.Equal("client:app", declaration.IdentityBinding?.Subject);
        Assert.Equal(["openid"], declaration.IdentityBinding?.IdentityScopes);
        Assert.True(declaration.ProvisionIdentityOnStartup);
        Assert.NotNull(identityAttribute);
        Assert.Equal("identity:development", identityAttribute.ProviderId);
        Assert.Equal("app", identityAttribute.Name);
        Assert.Equal("client:app", identityAttribute.Subject);
        Assert.Equal(["openid"], identityAttribute.Scopes);
        Assert.True(appDefinition.GetProvisionIdentityOnStartupAttribute());
        Assert.False(declarations.ShouldAutoStart(declaration.ResourceId));
        Assert.False(declarations.ShouldAutoStartAsDependency(declaration.ResourceId));
        Assert.Equal("configuration.store:settings", grant.TargetResourceId);
        Assert.Equal("configuration.settings.read", grant.Permission);
        Assert.Equal(ResourcePrincipalKind.ResourceIdentity, grant.Principal.Kind);
        Assert.Equal("cloudshell.network:api", grant.Principal.SourceResourceId);
        Assert.Equal("configuration.settings.read", grantAttribute.Permission);
        Assert.Equal(ResourcePrincipalAttributeKinds.ResourceIdentity, grantAttribute.Principal.Kind);
        Assert.Equal("cloudshell.network:api", grantAttribute.Principal.SourceResourceId);
    }

    [Fact]
    public async Task Host_DefineResourcesRegistersLazyDefaultResourceDeclarations()
    {
        var services = new ServiceCollection();
        services
            .AddCloudShellControlPlane()
            .DefineResources(resources =>
            {
                resources
                    .AddContainerApplication("api")
                    .WithImage("api:latest");
            });
        using var serviceProvider = services.BuildServiceProvider();
        var declarations = serviceProvider.GetRequiredService<ResourceDeclarationStore>();

        var defaultHostDeclaration = Assert.Single(
            declarations.GetDeclarations(),
            declaration => string.Equals(
                declaration.ResourceId,
                ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId,
                StringComparison.OrdinalIgnoreCase));
        var snapshot = await serviceProvider
            .GetRequiredService<ResourceGraphModel>()
            .GetSnapshotAsync();

        Assert.Equal(ResourceModelResourceProvider.DefaultProviderId, defaultHostDeclaration.ProviderId);
        Assert.Contains(snapshot.Resources, resource =>
            resource.EffectiveResourceId == ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId);
    }

    [Fact]
    public void ControlPlaneResourceGraphBuilder_RequiresHostIdentityProviderContext()
    {
        var graph = new ControlPlaneResourceGraphBuilder();

        var exception = Assert.Throws<InvalidOperationException>(() => graph.GetIdentityProvider());

        Assert.Contains("No default identity provider", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Host_DefineResourcesConsumesHostIdentityProviderContext()
    {
        var identityProvider = new ResourceIdentityProviderDefinition(
            "identity:development",
            "Development identity",
            ResourceIdentityProviderKind.BuiltIn,
            new Dictionary<string, string>());
        var services = new ServiceCollection();
        services
            .AddCloudShellControlPlane()
            .AddIdentityProvider(identityProvider, useAsDefault: true)
            .DefineResources(resources =>
            {
                var configuredIdentityProvider = resources.GetIdentityProvider();

                resources
                    .AddNetwork("api")
                    .RequireIdentity(name: "api");

                Assert.Equal(identityProvider.Id, configuredIdentityProvider.Id);
                var alice = configuredIdentityProvider.GetUser("alice", displayName: "Alice");
                Assert.Equal(ResourcePrincipalKind.User, alice.Kind);
                Assert.Equal("alice", alice.Id);
                Assert.Equal("Alice", alice.DisplayName);
                Assert.Equal("identity:development", alice.ProviderId);
            });
        using var serviceProvider = services.BuildServiceProvider();
        var declarations = serviceProvider.GetRequiredService<ResourceDeclarationStore>();
        var catalog = declarations.CreateIdentityProviderCatalog(new ResourceIdentityProviderCatalog());
        var provider = Assert.Single(declarations.GetIdentityProviders());
        var declaration = Assert.Single(
            declarations.GetDeclarations(),
            declaration => declaration.ResourceId == "cloudshell.network:api");

        Assert.Equal("identity:development", provider.Id);
        Assert.Equal("identity:development", declarations.DefaultIdentityProviderId);
        Assert.Equal("identity:development", catalog.DefaultProviderId);
        Assert.Equal(ResourceIdentityBindingKind.Required, declaration.IdentityBinding?.Kind);
        Assert.Equal("api", declaration.IdentityBinding?.Name);
    }

    [Fact]
    public void Host_DefineResourcesCanReadConfiguredDefaultIdentityProvider()
    {
        var identityProvider = new ResourceIdentityProviderDefinition(
            "identity:development",
            "Development identity",
            ResourceIdentityProviderKind.BuiltIn,
            new Dictionary<string, string>());
        var services = new ServiceCollection();
        services
            .AddCloudShellControlPlane()
            .AddIdentityProvider(identityProvider, useAsDefault: true)
            .DefineResources(resources =>
            {
                var configuredIdentityProvider = resources.GetIdentityProvider();

                resources
                    .AddNetwork("api")
                    .WithIdentity(configuredIdentityProvider, name: "api");
            });
        using var serviceProvider = services.BuildServiceProvider();
        var declarations = serviceProvider.GetRequiredService<ResourceDeclarationStore>();
        var provider = Assert.Single(declarations.GetIdentityProviders());
        var declaration = Assert.Single(
            declarations.GetDeclarations(),
            declaration => declaration.ResourceId == "cloudshell.network:api");

        Assert.Equal("identity:development", provider.Id);
        Assert.Equal("identity:development", declarations.DefaultIdentityProviderId);
        Assert.Equal("identity:development", declaration.IdentityBinding?.ProviderId);
        Assert.Equal("api", declaration.IdentityBinding?.Name);
    }

    [Fact]
    public async Task Host_DefineResourcesUsesConfiguredResourceIdConvention()
    {
        var services = new ServiceCollection();
        services
            .AddCloudShellControlPlane()
            .DefineResources(
                resources =>
                {
                    resources.AddNetwork("app");
                },
                resourceIdConvention: new TestResourceIdConvention("host"));
        using var serviceProvider = services.BuildServiceProvider();

        var snapshot = await serviceProvider
            .GetRequiredService<ResourceGraphModel>()
            .GetSnapshotAsync();
        var resource = Assert.Single(snapshot.Resources);

        Assert.Equal("host/cloudshell.network/app", resource.EffectiveResourceId);
    }

    [Fact]
    public async Task Host_DefineInitialTemplateRegistersTemplateInitialGraph()
    {
        var services = new ServiceCollection();
        services
            .AddCloudShellControlPlane()
            .DefineInitialTemplate(
                "grouped",
                resources =>
                {
                    resources.AddNetwork("app");
                },
                environmentId: "local",
                metadata: new Dictionary<string, string>
                {
                    ["source"] = "test"
                });
        using var serviceProvider = services.BuildServiceProvider();

        var snapshot = await serviceProvider
            .GetRequiredService<ResourceGraphModel>()
            .GetSnapshotAsync();
        var resource = Assert.Single(snapshot.Resources);

        Assert.Equal(NetworkResourceTypeProvider.ResourceTypeId, resource.TypeId);
        Assert.Equal("cloudshell.network:app", resource.EffectiveResourceId);
    }

    [Fact]
    public void ResourceDefinitionBuilder_ProjectsIdentityAuthoringReferences()
    {
        var graph = new ResourceGraphBuilder();
        var api = graph.AddDotnetProject("api", "src/Api/Api.csproj");

        var identity = api.Identity("api-service");
        var principal = api.Principal(
            "api-service",
            displayName: "API service",
            providerId: "identity:development");

        Assert.Equal("application.dotnet-app:api", identity.ResourceId);
        Assert.Equal("api-service", identity.Name);
        Assert.Equal("application.dotnet-app:api/api-service", api.IdentityClientId("api-service"));
        Assert.Equal("application.dotnet-app:api", api.IdentityClientId());
        Assert.Equal(ResourcePrincipalKind.ResourceIdentity, principal.Kind);
        Assert.Equal("application.dotnet-app:api/identities/api-service", principal.Id);
        Assert.Equal("application.dotnet-app:api", principal.SourceResourceId);
        Assert.Equal("api-service", principal.SourceIdentityName);
        Assert.Equal("API service", principal.DisplayName);
        Assert.Equal("identity:development", principal.ProviderId);
    }

    [Fact]
    public void ResourceGraphBuilder_AddDotnetAppSupportsFluentProjectConfiguration()
    {
        var graph = new ResourceGraphBuilder();

        graph
            .AddDotnetApp("api")
            .WithProjectPath("src/Api/Api.csproj")
            .UseLaunchSettings(false);

        var resource = Assert.Single(graph.BuildTemplate("local").Resources);

        Assert.Equal("application.dotnet-app:api", resource.EffectiveResourceId);
        Assert.Equal(AspNetCoreProjectResourceTypeProvider.ResourceTypeId, resource.TypeId);
        Assert.Equal("src/Api/Api.csproj", resource.ResourceAttributeValues[
            AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath].StringValue);
        Assert.Equal(false, resource.ResourceAttributeValues[
            AspNetCoreProjectResourceTypeProvider.Attributes.UseLaunchSettings].BooleanValue);
        Assert.True(resource.ResourceAttributeValues.ContainsKey(
            ResourceLogSourceAttributeIds.LogSources));
    }

    [Fact]
    public void ResourceGraphBuilder_AddDotnetAppSupportsFluentExecutableConfiguration()
    {
        var graph = new ResourceGraphBuilder();

        graph
            .AddDotnetApp("api")
            .WithExecutablePath("publish/Api.dll")
            .WithArguments("--urls http://localhost:5010");

        var resource = Assert.Single(graph.BuildTemplate("local").Resources);

        Assert.Equal("application.dotnet-app:api", resource.EffectiveResourceId);
        Assert.Equal("publish/Api.dll", resource.ResourceAttributeValues[
            AspNetCoreProjectResourceTypeProvider.Attributes.ExecutablePath].StringValue);
        Assert.Equal("--urls http://localhost:5010", resource.ResourceAttributeValues[
            AspNetCoreProjectResourceTypeProvider.Attributes.ProjectArguments].StringValue);
        Assert.False(resource.ResourceAttributeValues.ContainsKey(
            ResourceAttributeId.Create("dotnet.executablePath")));
    }

    [Fact]
    public void ResourceGraphBuilder_BuildsManualNetworkDefinition()
    {
        var graph = new ResourceGraphBuilder();

        graph
            .AddNetwork("app")
            .WithDisplayName("App Network")
            .WithHostReadiness("hostReady")
            .WithMappingProviders("local-host", "dns");

        var template = graph.BuildTemplate("app-network", environmentId: "local");

        var definition = Assert.Single(template.Resources);
        Assert.Equal("app-network", template.Name);
        Assert.Equal("local", template.EnvironmentId);
        Assert.Equal("app", definition.Name);
        Assert.Equal("cloudshell.network:app", definition.EffectiveResourceId);
        Assert.Equal(NetworkResourceTypeProvider.ResourceTypeId, definition.TypeId);
        Assert.Equal(NetworkResourceTypeProvider.ProviderId, definition.ProviderId);
        Assert.Equal("App Network", definition.DisplayName);
        Assert.Equal(
            "hostReady",
            definition.ResourceAttributeValues[
                NetworkResourceTypeProvider.Attributes.HostReadiness].StringValue);
        Assert.Equal(
            "local-host,dns",
            definition.ResourceAttributeValues[
                NetworkResourceTypeProvider.Attributes.MappingProviders].StringValue);
    }

    [Fact]
    public async Task ResourceGraphBuilder_FeedsGraphApplyPipeline()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddNetworkResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        graph
            .AddNetwork("app")
            .WithDisplayName("App Network")
            .WithNetworkKind("Logical")
            .WithHostReadiness("logicalOnly");

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                graph.BuildTemplate("app-network", environmentId: "local"),
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 12, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
        var snapshot = await serviceProvider
            .GetRequiredService<ResourceGraphModel>()
            .GetSnapshotAsync();
        var state = Assert.Single(snapshot.Resources);

        Assert.Equal("cloudshell.network:app", state.EffectiveResourceId);
        Assert.Equal(NetworkResourceTypeProvider.ResourceTypeId, state.TypeId);
        Assert.Equal("App Network", state.DisplayName);
        Assert.NotNull(state.Attributes);
        Assert.Equal(
            "Logical",
            state.Attributes[NetworkResourceTypeProvider.Attributes.NetworkKind].StringValue);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsServiceDefinitionsWithDependencies()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddNetworkResourceType();
        services.AddConfigurationStoreResourceType();
        services.AddSecretsVaultResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var network = graph
            .AddNetwork("app")
            .WithDisplayName("App Network");

        graph
            .AddConfigurationStore("settings")
            .WithDisplayName("Settings")
            .WithEndpoint("http://localhost:5101/api/configuration/stores/settings/settings")
            .DependsOn(network);
        graph
            .AddSecretsVault("secrets")
            .WithDisplayName("Secrets")
            .WithEndpoint("http://localhost:5102/api/secrets/vaults/secrets/secrets")
            .DependsOn(network);

        var template = graph.BuildTemplate("settings-and-secrets", environmentId: "local");

        Assert.Equal(3, template.Resources.Count);
        var settings = Assert.Single(template.Resources, resource =>
            resource.TypeId == ConfigurationStoreResourceTypeProvider.ResourceTypeId);
        var secrets = Assert.Single(template.Resources, resource =>
            resource.TypeId == SecretsVaultResourceTypeProvider.ResourceTypeId);

        Assert.Equal("configuration.store:settings", settings.EffectiveResourceId);
        Assert.Equal(ConfigurationStoreResourceTypeProvider.ProviderId, settings.ProviderId);
        Assert.Equal("Settings", settings.DisplayName);
        Assert.Equal(
            "http://localhost:5101/api/configuration/stores/settings/settings",
            settings.ResourceAttributeValues[
                ConfigurationStoreResourceTypeProvider.Attributes.Endpoint].StringValue);
        var settingsDependency = Assert.Single(settings.StartupDependencies);
        Assert.True(settingsDependency.TryGetDependsOnResourceId(out var settingsDependencyId));
        Assert.Equal("cloudshell.network:app", settingsDependencyId);

        Assert.Equal("secrets.vault:secrets", secrets.EffectiveResourceId);
        Assert.Equal(SecretsVaultResourceTypeProvider.ProviderId, secrets.ProviderId);
        Assert.Equal("Secrets", secrets.DisplayName);
        Assert.Equal(
            "http://localhost:5102/api/secrets/vaults/secrets/secrets",
            secrets.ResourceAttributeValues[
                SecretsVaultResourceTypeProvider.Attributes.Endpoint].StringValue);
        var secretsDependency = Assert.Single(secrets.StartupDependencies);
        Assert.True(secretsDependency.TryGetDependsOnResourceId(out var secretsDependencyId));
        Assert.Equal("cloudshell.network:app", secretsDependencyId);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 13, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
        var snapshot = await serviceProvider
            .GetRequiredService<ResourceGraphModel>()
            .GetSnapshotAsync();

        Assert.Equal(3, snapshot.Resources.Count);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsStorageAndVolumeDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddStorageResourceType();
        services.AddCloudShellVolumeResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var storage = graph.AddLocalStorage(
            "local",
            "Data/storage/local");

        storage.AddVolume(
            "data",
            subPath: "data",
            maxSizeBytes: 10 * 1024 * 1024);

        var template = graph.BuildTemplate("storage-volume", environmentId: "local");

        Assert.Equal(2, template.Resources.Count);
        var storageDefinition = Assert.Single(template.Resources, resource =>
            resource.TypeId == StorageResourceTypeProvider.ResourceTypeId);
        var volumeDefinition = Assert.Single(template.Resources, resource =>
            resource.TypeId == CloudShellVolumeResourceTypeProvider.ResourceTypeId);
        Assert.Equal("cloudshell.storage:local", storageDefinition.EffectiveResourceId);
        Assert.Equal("local", storageDefinition.ResourceAttributeValues[
            StorageResourceTypeProvider.Attributes.Provider].StringValue);
        Assert.Equal("FileSystem", storageDefinition.ResourceAttributeValues[
            StorageResourceTypeProvider.Attributes.Medium].StringValue);
        Assert.Equal("Data/storage/local", storageDefinition.ResourceAttributeValues[
            StorageResourceTypeProvider.Attributes.Location].StringValue);

        Assert.Equal("cloudshell.volume:data", volumeDefinition.EffectiveResourceId);
        Assert.Equal("local", volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.Provider].StringValue);
        Assert.Equal("FileSystem", volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.StorageMedium].StringValue);
        Assert.Equal("data", volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.SubPath].StringValue);
        Assert.Equal(true, volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.Persistent].BooleanValue);
        Assert.Equal(10 * 1024 * 1024, volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.MaxSizeBytes].IntegerValue);
        Assert.Equal(VolumeMaxSizeEnforcementModes.Advisory, volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.MaxSizeEnforcement].StringValue);
        var dependency = Assert.Single(volumeDefinition.StartupDependencies);
        Assert.True(dependency.TryGetDependsOnResourceId(out var dependencyId));
        Assert.Equal(storage.EffectiveResourceId, dependencyId);
        Assert.Equal(StorageResourceTypeProvider.ResourceTypeId, dependency.TypeId);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 14, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsDirectLocalVolumeDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddCloudShellVolumeResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();

        graph.AddVolume(
            "data",
            path: "./Data/storage/data",
            accessMode: StorageVolumeAccessMode.ReadWriteMany,
            maxSizeBytes: 5 * 1024 * 1024);
        graph.AddVolume("current");

        var template = graph.BuildTemplate("direct-volume", environmentId: "local");

        Assert.Equal(2, template.Resources.Count);
        var volumeDefinition = Assert.Single(template.Resources, resource =>
            resource.Name == "data");
        var currentDirectoryVolume = Assert.Single(template.Resources, resource =>
            resource.Name == "current");
        Assert.Equal("cloudshell.volume:data", volumeDefinition.EffectiveResourceId);
        Assert.Equal("local", volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.Provider].StringValue);
        Assert.Equal("FileSystem", volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.StorageMedium].StringValue);
        Assert.Equal("./Data/storage/data", volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.Location].StringValue);
        Assert.Equal("ReadWriteMany", volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.AccessMode].StringValue);
        Assert.Equal(5 * 1024 * 1024, volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.MaxSizeBytes].IntegerValue);
        Assert.Empty(volumeDefinition.StartupDependencies);
        Assert.Equal(".", currentDirectoryVolume.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.Location].StringValue);
        Assert.Empty(currentDirectoryVolume.StartupDependencies);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 14, 30, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsSqlServerAndDatabaseDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddStorageResourceType();
        services.AddCloudShellVolumeResourceType();
        services.AddNetworkResourceType();
        services.AddContainerHostResourceType();
        services.AddSqlServerResourceType();
        services.AddSqlDatabaseResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var volume = graph.AddVolume(
            "sql-data",
            path: "./Data/storage/sql-server");
        var server = graph
            .AddSqlServer("sql")
            .WithVersion("2022")
            .WithEdition("Developer")
            .AddEndpointRequest(
                "tds",
                "tcp",
                targetPort: 1433,
                host: "localhost",
                port: 14334,
                exposure: "Local")
            .MountVolume(volume, "/var/opt/mssql")
            .DeclareDatabase("appdb", "Application DB", ensureCreated: true);

        graph
            .AddSqlDatabase("appdb")
            .BelongsToServer(server)
            .EnsureCreated();

        var template = graph.BuildTemplate("sql-app", environmentId: "local");

        Assert.Equal(5, template.Resources.Count);
        var volumeDefinition = Assert.Single(template.Resources, resource =>
            resource.TypeId == CloudShellVolumeResourceTypeProvider.ResourceTypeId);
        var hostNetwork = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId);
        var containerHost = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId);
        var sqlServer = Assert.Single(template.Resources, resource =>
            resource.TypeId == SqlServerResourceTypeProvider.ResourceTypeId);
        var sqlDatabase = Assert.Single(template.Resources, resource =>
            resource.TypeId == SqlDatabaseResourceTypeProvider.ResourceTypeId);
        Assert.Equal("./Data/storage/sql-server", volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.Location].StringValue);
        Assert.Equal("application.sql-server:sql", sqlServer.EffectiveResourceId);
        Assert.Equal("2022", sqlServer.ResourceAttributeValues[
            SqlServerResourceTypeProvider.Attributes.Version].StringValue);
        Assert.Equal("Host", hostNetwork.ResourceAttributeValues[
            NetworkResourceTypeProvider.Attributes.NetworkKind].StringValue);
        Assert.Equal("Docker", containerHost.ResourceAttributeValues[
            ContainerHostResourceTypeProvider.Attributes.HostKind].StringValue);
        var endpoint = Assert.Single(sqlServer.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
            SqlServerResourceTypeProvider.Attributes.EndpointRequests) ?? []);
        Assert.Equal("tds", endpoint.Name);
        Assert.Equal(1433, endpoint.TargetPort);
        Assert.Equal(14334, endpoint.Port);
        Assert.NotNull(endpoint.Network);
        Assert.True(endpoint.Network!.TryGetResourceId(out var endpointNetworkId));
        Assert.Equal(hostNetwork.EffectiveResourceId, endpointNetworkId);
        var databaseConfiguration = Assert.Single(sqlServer.ResourceAttributeValues.GetObject<SqlServerDatabaseDefinition[]>(
            SqlServerResourceTypeProvider.Attributes.Databases) ?? []);
        Assert.Equal("appdb", databaseConfiguration.Name);
        Assert.Equal("Application DB", databaseConfiguration.DisplayName);
        Assert.True(databaseConfiguration.EnsureCreated);
        var volumeConsumer = sqlServer.GetCapability<VolumeConsumerDefinition>(
            VolumeConsumerCapabilityProvider.CapabilityIdValue);
        Assert.True(sqlServer.ResourceAttributeValues.ContainsKey(
            ResourceAttributeId.Create(VolumeConsumerCapabilityProvider.CapabilityIdValue.ToString())));
        Assert.Null(sqlServer.Capabilities);
        var mount = Assert.Single(volumeConsumer!.Mounts);
        Assert.Equal(volume.EffectiveResourceId, mount.Volume);
        Assert.Equal("/var/opt/mssql", mount.TargetPath);

        Assert.Equal("application.sql-database:appdb", sqlDatabase.EffectiveResourceId);
        Assert.Equal("appdb", sqlDatabase.ResourceAttributeValues[
            SqlDatabaseResourceTypeProvider.Attributes.DatabaseName].StringValue);
        Assert.Equal(true, sqlDatabase.ResourceAttributeValues[
            SqlDatabaseResourceTypeProvider.Attributes.EnsureCreated].BooleanValue);
        var dependency = Assert.Single(sqlDatabase.StartupDependencies);
        Assert.True(dependency.TryGetDependsOnResourceId(out var dependencyId));
        Assert.Equal(server.EffectiveResourceId, dependencyId);
        Assert.Equal(SqlServerResourceTypeProvider.ResourceTypeId, dependency.TypeId);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 15, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsRabbitMQDefinition()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddStorageResourceType();
        services.AddCloudShellVolumeResourceType();
        services.AddNetworkResourceType();
        services.AddContainerHostResourceType();
        services.AddRabbitMQResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var volume = graph.AddVolume(
            "rabbitmq-data",
            path: "./Data/storage/rabbitmq");
        var broker = graph
            .AddRabbitMQ("rabbitmq")
            .WithVersion("3")
            .WithAmqpEndpoint(host: "localhost", port: 5672)
            .WithManagementEndpoint(host: "localhost", port: 15672)
            .MountVolume(volume, RabbitMQResourceDefaults.DataPath);

        var template = graph.BuildTemplate("rabbitmq-app", environmentId: "local");

        Assert.Equal(4, template.Resources.Count);
        var volumeDefinition = Assert.Single(template.Resources, resource =>
            resource.TypeId == CloudShellVolumeResourceTypeProvider.ResourceTypeId);
        var hostNetwork = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId);
        var containerHost = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId);
        var rabbitMQ = Assert.Single(template.Resources, resource =>
            resource.TypeId == RabbitMQResourceTypeProvider.ResourceTypeId);
        Assert.Equal("./Data/storage/rabbitmq", volumeDefinition.ResourceAttributeValues[
            CloudShellVolumeResourceTypeProvider.Attributes.Location].StringValue);
        Assert.Equal("application.rabbitmq:rabbitmq", rabbitMQ.EffectiveResourceId);
        Assert.Equal("3", rabbitMQ.ResourceAttributeValues[
            RabbitMQResourceTypeProvider.Attributes.Version].StringValue);
        Assert.Equal("Host", hostNetwork.ResourceAttributeValues[
            NetworkResourceTypeProvider.Attributes.NetworkKind].StringValue);
        Assert.Equal("Docker", containerHost.ResourceAttributeValues[
            ContainerHostResourceTypeProvider.Attributes.HostKind].StringValue);
        var endpoints = rabbitMQ.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
            RabbitMQResourceTypeProvider.Attributes.EndpointRequests) ?? [];
        Assert.Equal(2, endpoints.Length);
        var amqp = Assert.Single(endpoints, endpoint => endpoint.Name == "amqp");
        Assert.Equal("tcp", amqp.Protocol);
        Assert.Equal(5672, amqp.TargetPort);
        Assert.Equal(5672, amqp.Port);
        Assert.NotNull(amqp.Network);
        Assert.True(amqp.Network!.TryGetResourceId(out var endpointNetworkId));
        Assert.Equal(hostNetwork.EffectiveResourceId, endpointNetworkId);
        var management = Assert.Single(endpoints, endpoint => endpoint.Name == "management");
        Assert.Equal("http", management.Protocol);
        Assert.Equal(15672, management.TargetPort);
        Assert.Equal(15672, management.Port);
        var volumeConsumer = rabbitMQ.GetCapability<VolumeConsumerDefinition>(
            VolumeConsumerCapabilityProvider.CapabilityIdValue);
        var logSources = rabbitMQ.GetCapability<ResourceLogSourceDefinitionSet>(
            ResourceLogSourceCapabilityIds.LogSources);
        Assert.True(rabbitMQ.ResourceAttributeValues.ContainsKey(
            ResourceAttributeId.Create(VolumeConsumerCapabilityProvider.CapabilityIdValue.ToString())));
        Assert.True(rabbitMQ.ResourceAttributeValues.ContainsKey(
            ResourceLogSourceAttributeIds.LogSources));
        Assert.Null(rabbitMQ.Capabilities);
        var mount = Assert.Single(volumeConsumer!.Mounts);
        Assert.Equal(volume.EffectiveResourceId, mount.Volume);
        Assert.Equal(RabbitMQResourceDefaults.DataPath, mount.TargetPath);
        var logSource = Assert.Single(logSources!.Sources ?? []);
        Assert.Equal("container", logSource.Id);
        Assert.Equal(ResourceLogSourceDefinitionValues.Container, logSource.Kind);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 7, 3, 12, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsContainerHostAndApplicationDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddStorageResourceType();
        services.AddCloudShellVolumeResourceType();
        services.AddNetworkResourceType();
        services.AddDockerHostResourceType();
        services.AddContainerApplicationResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var volume = graph.AddVolume(
            "data",
            path: "./Data/storage/api");
        var host = graph
            .AddDockerHost("engine")
            .UseLocalDocker();

        graph
            .AddContainerApplication("api")
            .UseDockerHost(host)
            .WithImage("example/api:1.0")
            .WithRegistry("registry.local")
            .WithReplicas(2)
            .WithCookieSessionAffinity("CloudShellReplica", durationSeconds: 3600)
            .AddEndpointRequest(
                "http",
                "http",
                targetPort: 8080,
                host: "localhost",
                port: 5092,
                exposure: "Local")
            .AddHealthCheck(ResourceHealthCheckDefinition.Http(
                "/health",
                endpointName: "http"))
            .MountVolume(volume, "/data");

        var template = graph.BuildTemplate("container-app", environmentId: "local");

        Assert.Equal(4, template.Resources.Count);
        var hostDefinition = Assert.Single(template.Resources, resource =>
            resource.TypeId == DockerHostResourceTypeProvider.ResourceTypeId);
        var hostNetwork = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId);
        var appDefinition = Assert.Single(template.Resources, resource =>
            resource.TypeId == ContainerApplicationResourceTypeProvider.ResourceTypeId);
        Assert.DoesNotContain(template.Resources, resource =>
            resource.EffectiveResourceId == ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId);
        Assert.Equal("docker.host:engine", hostDefinition.EffectiveResourceId);
        Assert.Equal("local", hostDefinition.ResourceAttributeValues[
            DockerHostResourceTypeProvider.Attributes.HostKind].StringValue);
        Assert.Equal("unix:///var/run/docker.sock", hostDefinition.ResourceAttributeValues[
            DockerHostResourceTypeProvider.Attributes.Endpoint].StringValue);
        Assert.Equal(true, hostDefinition.ResourceAttributeValues[
            DockerHostResourceTypeProvider.Attributes.IsDefault].BooleanValue);

        Assert.Equal("application.container-app:api", appDefinition.EffectiveResourceId);
        Assert.Equal("example/api:1.0", appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerImage].StringValue);
        Assert.Equal("registry.local", appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerRegistry].StringValue);
        Assert.Equal(2, appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerReplicas].IntegerValue);
        Assert.Equal("Cookie", appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.RoutingSessionAffinityMode].StringValue);
        Assert.Equal("CloudShellReplica", appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.RoutingSessionAffinityCookieName].StringValue);
        Assert.Equal(3600, appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.RoutingSessionAffinityDurationSeconds].IntegerValue);
        var endpoint = Assert.Single(appDefinition.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
            ContainerApplicationResourceTypeProvider.Attributes.EndpointRequests) ?? []);
        Assert.Equal("http", endpoint.Name);
        Assert.Equal(8080, endpoint.TargetPort);
        Assert.Equal(5092, endpoint.Port);
        Assert.NotNull(endpoint.Network);
        Assert.True(endpoint.Network!.TryGetResourceId(out var endpointNetworkId));
        Assert.Equal(hostNetwork.EffectiveResourceId, endpointNetworkId);
        var healthChecks = appDefinition.GetCapability<ResourceHealthCheckDefinitionSet>(
            ResourceHealthCheckCapabilityIds.HealthChecks);
        Assert.True(appDefinition.ResourceAttributeValues.ContainsKey(
            ResourceHealthCheckAttributeIds.HealthChecks));
        var healthCheck = Assert.Single(healthChecks?.Checks ?? []);
        Assert.Equal("/health", healthCheck.Source.Http?.Path);
        Assert.True(appDefinition.ResourceAttributeValues.ContainsKey(
            ResourceLogSourceAttributeIds.LogSources));
        Assert.NotNull(appDefinition.GetCapability<ResourceLogSourceDefinitionSet>(
            ResourceLogSourceCapabilityIds.LogSources));
        var dependency = Assert.Single(appDefinition.StartupDependencies);
        Assert.True(dependency.TryGetDependsOnResourceId(out var dependencyId));
        Assert.Equal(host.EffectiveResourceId, dependencyId);
        Assert.Equal(DockerHostResourceTypeProvider.ResourceTypeId, dependency.TypeId);
        var volumeConsumer = appDefinition.GetCapability<VolumeConsumerDefinition>(
            VolumeConsumerCapabilityProvider.CapabilityIdValue);
        Assert.True(appDefinition.ResourceAttributeValues.ContainsKey(
            ResourceAttributeId.Create(VolumeConsumerCapabilityProvider.CapabilityIdValue.ToString())));
        var mount = Assert.Single(volumeConsumer!.Mounts);
        Assert.Equal(volume.EffectiveResourceId, mount.Volume);
        Assert.Equal("/data", mount.TargetPath);
        Assert.NotEqual("api", mount.TargetPath);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 16, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildsContainerApplicationVirtualNetworkEndpointRequest()
    {
        var services = new ServiceCollection();
        services.AddContainerApplicationResourceType();
        services.AddVirtualNetworkResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var network = graph
            .AddVirtualNetwork("apps")
            .WithDisplayName("Apps network");

        graph
            .AddContainerApplication("api")
            .WithImage("ghcr.io/example/api:latest")
            .WithHttpEndpoint(
                name: "vnet-http",
                targetPort: 8080,
                port: 80,
                exposure: "Network",
                ipAddress: "10.42.0.20",
                network: network,
                assignment: "Manual");

        var template = graph.BuildTemplate("container-app-vnet", environmentId: "local");
        var appDefinition = Assert.Single(template.Resources, resource =>
            resource.TypeId == ContainerApplicationResourceTypeProvider.ResourceTypeId);
        var endpoint = Assert.Single(appDefinition.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
            ContainerApplicationResourceTypeProvider.Attributes.EndpointRequests) ?? []);

        Assert.Equal("vnet-http", endpoint.Name);
        Assert.Equal("http", endpoint.Protocol);
        Assert.Equal(8080, endpoint.TargetPort);
        Assert.Equal(80, endpoint.Port);
        Assert.Equal("Network", endpoint.Exposure);
        Assert.Equal("Manual", endpoint.Assignment);
        Assert.Equal("10.42.0.20", endpoint.IpAddress);
        Assert.NotNull(endpoint.Network);
        Assert.True(endpoint.Network!.TryGetResourceId(out var networkResourceId));
        Assert.Equal(network.EffectiveResourceId, networkResourceId);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsExecutableAndProjectDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddStorageResourceType();
        services.AddCloudShellVolumeResourceType();
        services.AddNetworkResourceType();
        services.AddConfigurationStoreResourceType();
        services.AddExecutableApplicationResourceType();
        services.AddDotnetAppResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var volume = graph.AddVolume(
            "app-data",
            path: "./Data/storage/app");
        var settings = graph
            .AddConfigurationStore("settings")
            .WithEndpoint("http://localhost:5101/api/configuration/stores/settings/settings");

        graph
            .AddExecutableApplication("worker")
            .WithCommand("dotnet", "run --project src/Worker/Worker.csproj", "src/Worker")
            .MountVolume(volume, "App_Data");
        graph
            .AddDotnetProject("api", "src/Api/Api.csproj")
            .WithHotReload()
            .UseLaunchSettings(false)
            .WithServiceDiscovery()
            .AddEndpointRequest(
                "http",
                "http",
                host: "localhost",
                port: 5010,
                exposure: "Local")
            .WithEnvironmentVariable(
                "CLOUDSHELL_TRACE_INGEST_ENDPOINT",
                "http://localhost:5104/api/control-plane/v1/traces/ingest")
            .WithReference(settings)
            .MountVolume(volume, "App_Data")
            .WithHttpLivenessCheck(
                "/alive",
                endpointName: "http",
                interval: TimeSpan.FromSeconds(10));

        var template = graph.BuildTemplate("project-app", environmentId: "local");

        Assert.Equal(5, template.Resources.Count);
        var executable = Assert.Single(template.Resources, resource =>
            resource.TypeId == ExecutableApplicationResourceTypeProvider.ResourceTypeId);
        var hostNetwork = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId);
        var project = Assert.Single(template.Resources, resource =>
            resource.TypeId == AspNetCoreProjectResourceTypeProvider.ResourceTypeId);
        Assert.Equal("application.executable:worker", executable.EffectiveResourceId);
        Assert.Equal("dotnet", executable.ResourceAttributeValues[
            ExecutableApplicationResourceTypeProvider.Attributes.ExecutablePath].StringValue);
        var executableConfiguration = executable.ResourceAttributeValues.GetObject<ExecutableApplicationConfiguration>(
            ExecutableApplicationResourceTypeProvider.Attributes.Command);
        Assert.Equal("dotnet", executableConfiguration!.Path);
        Assert.Equal("run --project src/Worker/Worker.csproj", executableConfiguration.Arguments);
        Assert.Equal("src/Worker", executableConfiguration.WorkingDirectory);
        Assert.Null(executable.Capabilities);

        Assert.Equal("application.dotnet-app:api", project.EffectiveResourceId);
        Assert.Equal("src/Api/Api.csproj", project.ResourceAttributeValues[
            AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath].StringValue);
        Assert.Equal(false, project.ResourceAttributeValues[
            AspNetCoreProjectResourceTypeProvider.Attributes.UseLaunchSettings].BooleanValue);
        Assert.Equal("api", project.ResourceAttributeValues[
            AspNetCoreProjectResourceTypeProvider.Attributes.ServiceDiscoveryName].StringValue);
        var endpoint = Assert.Single(project.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
            AspNetCoreProjectResourceTypeProvider.Attributes.EndpointRequests) ?? []);
        Assert.Equal("http", endpoint.Name);
        Assert.NotNull(endpoint.Network);
        Assert.True(endpoint.Network!.TryGetResourceId(out var endpointNetworkId));
        Assert.Equal(hostNetwork.EffectiveResourceId, endpointNetworkId);
        Assert.Equal(5010, endpoint.Port);
        var environmentVariables = project.ResourceAttributeValues
            .GetObject<Dictionary<string, ResourceEnvironmentVariableValue>>(
                EnvironmentVariablesCapabilityProvider.AttributeId) ?? [];
        Assert.True(environmentVariables.ContainsKey("CLOUDSHELL_TRACE_INGEST_ENDPOINT"));
        var reference = Assert.Single(project.ResourceAttributeValues.GetObject<ResourceReference[]>(
            AspNetCoreProjectResourceTypeProvider.Attributes.References) ?? []);
        Assert.Equal(ResourceReferenceRelationships.Reference, reference.Relationship);
        Assert.Equal(settings.EffectiveResourceId, reference.Value);
        Assert.Equal(ConfigurationStoreResourceTypeProvider.ResourceTypeId, reference.TypeId);
        var healthChecks = project.GetCapability<ResourceHealthCheckDefinitionSet>(
            ResourceHealthCheckCapabilityIds.HealthChecks);
        Assert.True(project.ResourceAttributeValues.ContainsKey(
            ResourceHealthCheckAttributeIds.HealthChecks));
        var healthCheck = Assert.Single(healthChecks!.Checks ?? []);
        Assert.Equal("alive", healthCheck.Name);
        Assert.True(project.ResourceAttributeValues.ContainsKey(
            ResourceLogSourceAttributeIds.LogSources));
        Assert.NotNull(project.GetCapability<ResourceLogSourceDefinitionSet>(
            ResourceLogSourceCapabilityIds.LogSources));
        var projectVolumeConsumer = project.GetCapability<VolumeConsumerDefinition>(
            VolumeConsumerCapabilityProvider.CapabilityIdValue);
        Assert.True(project.ResourceAttributeValues.ContainsKey(
            ResourceAttributeId.Create(VolumeConsumerCapabilityProvider.CapabilityIdValue.ToString())));
        Assert.Null(project.Capabilities);
        var projectMount = Assert.Single(projectVolumeConsumer!.Mounts);
        Assert.Equal(volume.EffectiveResourceId, projectMount.Volume);
        Assert.Equal("App_Data", projectMount.TargetPath);
        Assert.NotEqual("app", projectMount.TargetPath);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 17, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public void AspNetCoreProjectResourceDefinitionBuilder_CanDeclareVirtualNetworkPrivateEndpointRequest()
    {
        var graph = new ResourceGraphBuilder();
        var network = graph
            .AddVirtualNetwork("app", isDefault: true)
            .WithDisplayName("App Network");

        graph
            .AddDotnetProject("api", "src/Api/Api.csproj")
            .WithHttpEndpoint(
                name: "vnet-http",
                port: 80,
                targetPort: 80,
                exposure: "Network",
                ipAddress: "10.42.0.10",
                network: network,
                assignment: "Manual");

        var template = graph.BuildTemplate("app-network");
        var api = Assert.Single(template.Resources, resource =>
            resource.TypeId == AspNetCoreProjectResourceTypeProvider.ResourceTypeId);
        var endpoint = Assert.Single(api.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
            AspNetCoreProjectResourceTypeProvider.Attributes.EndpointRequests) ?? []);

        Assert.Equal("vnet-http", endpoint.Name);
        Assert.Equal(80, endpoint.TargetPort);
        Assert.Equal(80, endpoint.Port);
        Assert.Equal("10.42.0.10", endpoint.IpAddress);
        Assert.Equal("Network", endpoint.Exposure);
        Assert.Equal("Manual", endpoint.Assignment);
        Assert.NotNull(endpoint.Network);
        Assert.True(endpoint.Network!.TryGetResourceId(out var networkResourceId));
        Assert.Equal(network.EffectiveResourceId, networkResourceId);
        Assert.Equal(VirtualNetworkResourceTypeProvider.ResourceTypeId, endpoint.Network.TypeId);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsJavaScriptAppDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddNetworkResourceType();
        services.AddConfigurationStoreResourceType();
        services.AddJavaScriptAppResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var settings = graph
            .AddConfigurationStore("settings")
            .WithEndpoint("http://localhost:5101/api/configuration/stores/settings/settings");

        graph
            .AddJavaScriptApp("frontend", "src/frontend")
            .WithPackageManager("pnpm")
            .WithScript("dev")
            .WithArguments("-- --host 127.0.0.1")
            .WithServiceDiscovery()
            .WithHttpEndpoint(
                port: 5173,
                targetPort: 5173,
                host: "localhost")
            .WithEnvironmentVariable("NODE_ENV", "development")
            .WithReference(settings)
            .WithHttpLivenessCheck("/alive", endpointName: "http");

        var template = graph.BuildTemplate("javascript-app", environmentId: "local");

        var app = Assert.Single(template.Resources, resource =>
            resource.TypeId == JavaScriptAppResourceTypeProvider.ResourceTypeId);
        var hostNetwork = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId);
        Assert.Equal("application.javascript-app:frontend", app.EffectiveResourceId);
        Assert.Equal(JavaScriptAppResourceTypeProvider.ProviderId, app.ProviderId);
        Assert.Equal("src/frontend", app.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.ProjectPath].StringValue);
        Assert.Equal("node", app.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.Runtime].StringValue);
        Assert.Equal("pnpm", app.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.PackageManager].StringValue);
        Assert.Equal("dev", app.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.Script].StringValue);
        Assert.Equal("-- --host 127.0.0.1", app.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.Arguments].StringValue);
        Assert.Equal("frontend", app.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.ServiceDiscoveryName].StringValue);

        var endpoint = Assert.Single(app.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
            JavaScriptAppResourceTypeProvider.Attributes.EndpointRequests) ?? []);
        Assert.Equal("http", endpoint.Name);
        Assert.Equal(5173, endpoint.Port);
        Assert.Equal(5173, endpoint.TargetPort);
        Assert.NotNull(endpoint.Network);
        Assert.True(endpoint.Network!.TryGetResourceId(out var endpointNetworkId));
        Assert.Equal(hostNetwork.EffectiveResourceId, endpointNetworkId);

        var environmentVariables = app.ResourceAttributeValues
            .GetObject<Dictionary<string, ResourceEnvironmentVariableValue>>(
                EnvironmentVariablesCapabilityProvider.AttributeId) ?? [];
        Assert.Equal("development", environmentVariables["NODE_ENV"].Value);
        var reference = Assert.Single(app.ResourceAttributeValues.GetObject<ResourceReference[]>(
            JavaScriptAppResourceTypeProvider.Attributes.References) ?? []);
        Assert.Equal(ResourceReferenceRelationships.Reference, reference.Relationship);
        Assert.Equal(settings.EffectiveResourceId, reference.Value);
        Assert.Equal(ConfigurationStoreResourceTypeProvider.ResourceTypeId, reference.TypeId);
        Assert.NotNull(app.GetCapability<ResourceHealthCheckDefinitionSet>(
            ResourceHealthCheckCapabilityIds.HealthChecks));
        Assert.NotNull(app.GetCapability<ResourceLogSourceDefinitionSet>(
            ResourceLogSourceCapabilityIds.LogSources));

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 7, 2, 12, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildsBunJavaScriptAppDefinitions()
    {
        var graph = new ResourceGraphBuilder();

        graph
            .AddJavaScriptApp("frontend", "src/frontend")
            .WithBun()
            .WithScript("start");

        var template = graph.BuildTemplate("javascript-app", environmentId: "local");

        var app = Assert.Single(template.Resources, resource =>
            resource.TypeId == JavaScriptAppResourceTypeProvider.ResourceTypeId);
        Assert.Equal("bun", app.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.Runtime].StringValue);
        Assert.Equal("bun", app.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.PackageManager].StringValue);
        Assert.Equal("start", app.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.Script].StringValue);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildsJavaScriptAppAsContainerDefinition()
    {
        var graph = new ResourceGraphBuilder();

        var app = graph
            .AddJavaScriptApp("frontend", "src/frontend")
            .WithHttpEndpoint(
                port: 5173,
                targetPort: 8080,
                host: "localhost")
            .AsContainerApp(tag: "dev", dockerfile: "Dockerfile")
            .WithReplicas(3);

        var template = graph.BuildTemplate("javascript-container-app", environmentId: "local");

        var appDefinition = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == app.EffectiveResourceId);
        var hostDefinition = Assert.Single(template.Resources, resource =>
            resource.TypeId == ContainerHostResourceTypeProvider.ResourceTypeId);
        var hostNetwork = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId);

        Assert.Equal(ContainerApplicationResourceTypeProvider.ResourceTypeId, appDefinition.TypeId);
        Assert.Equal(ContainerApplicationResourceTypeProvider.ProviderId, appDefinition.ProviderId);
        Assert.Equal("application.container-app:frontend", appDefinition.EffectiveResourceId);
        Assert.Equal("src/frontend", appDefinition.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.ProjectPath].StringValue);
        Assert.Equal("node", appDefinition.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.Runtime].StringValue);
        Assert.Equal("npm", appDefinition.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.PackageManager].StringValue);
        Assert.Equal("dev", appDefinition.ResourceAttributeValues[
            JavaScriptAppResourceTypeProvider.Attributes.Script].StringValue);
        Assert.Equal("cloudshell-javascript-frontend:dev", appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerImage].StringValue);
        Assert.Equal("src/frontend", appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerBuildContext].StringValue);
        Assert.Equal("Dockerfile", appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerDockerfile].StringValue);
        Assert.Equal(3, appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerReplicas].IntegerValue);
        Assert.False(appDefinition.ResourceAttributeValues.ContainsKey(
            JavaScriptAppResourceTypeProvider.Attributes.EndpointRequests));

        var endpoint = Assert.Single(appDefinition.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
            ContainerApplicationResourceTypeProvider.Attributes.EndpointRequests) ?? []);
        Assert.Equal("http", endpoint.Name);
        Assert.Equal(5173, endpoint.Port);
        Assert.Equal(8080, endpoint.TargetPort);
        Assert.NotNull(endpoint.Network);
        Assert.True(endpoint.Network!.TryGetResourceId(out var endpointNetworkId));
        Assert.Equal(hostNetwork.EffectiveResourceId, endpointNetworkId);

        var dependency = Assert.Single(appDefinition.StartupDependencies);
        Assert.True(dependency.TryGetDependsOnResourceId(out var dependencyId));
        Assert.Equal(hostDefinition.EffectiveResourceId, dependencyId);
        Assert.Equal(ContainerHostResourceTypeProvider.ResourceTypeId, dependency.TypeId);
    }

    [Fact]
    public void ResourceGraphBuilder_PreservesContainerReplicasConfiguredBeforeContainerProjection()
    {
        var graph = new ResourceGraphBuilder();

        var app = graph
            .AddJavaScriptApp("frontend", "src/frontend")
            .WithReplicas(3)
            .AsContainerApp(tag: "dev", dockerfile: "Dockerfile");

        var template = graph.BuildTemplate("javascript-container-app", environmentId: "local");

        var appDefinition = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == app.EffectiveResourceId);
        Assert.Equal(3, appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerReplicas].IntegerValue);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsJavaAppDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddNetworkResourceType();
        services.AddConfigurationStoreResourceType();
        services.AddJavaAppResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var settings = graph
            .AddConfigurationStore("settings")
            .WithEndpoint("http://localhost:5101/api/configuration/stores/settings/settings");

        graph
            .AddJavaMavenApp("api", "src/api", "target/app.jar", "clean package -DskipTests")
            .WithJvmArguments("-Xmx256m")
            .WithArguments("--spring.profiles.active=dev")
            .WithServiceDiscovery()
            .WithHttpEndpoint(
                port: 5185,
                targetPort: 5185,
                host: "localhost")
            .WithEnvironmentVariable("APP_ENV", "development")
            .WithReference(settings)
            .WithHttpLivenessCheck("/alive", endpointName: "http");

        var template = graph.BuildTemplate("java-app", environmentId: "local");

        var app = Assert.Single(template.Resources, resource =>
            resource.TypeId == JavaAppResourceTypeProvider.ResourceTypeId);
        var hostNetwork = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId);
        Assert.Equal("application.java-app:api", app.EffectiveResourceId);
        Assert.Equal(JavaAppResourceTypeProvider.ProviderId, app.ProviderId);
        Assert.Equal("src/api", app.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.ProjectPath].StringValue);
        Assert.Equal("java", app.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.Command].StringValue);
        Assert.Equal("target/app.jar", app.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.ArtifactPath].StringValue);
        Assert.Equal(JavaAppBuildTools.Maven, app.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.BuildTool].StringValue);
        Assert.Equal("clean package -DskipTests", app.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.BuildArguments].StringValue);
        Assert.Equal("-Xmx256m", app.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.JvmArguments].StringValue);
        Assert.Equal("--spring.profiles.active=dev", app.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.Arguments].StringValue);
        Assert.Equal("api", app.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.ServiceDiscoveryName].StringValue);

        var endpoint = Assert.Single(app.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
            JavaAppResourceTypeProvider.Attributes.EndpointRequests) ?? []);
        Assert.Equal("http", endpoint.Name);
        Assert.Equal(5185, endpoint.Port);
        Assert.Equal(5185, endpoint.TargetPort);
        Assert.NotNull(endpoint.Network);
        Assert.True(endpoint.Network!.TryGetResourceId(out var endpointNetworkId));
        Assert.Equal(hostNetwork.EffectiveResourceId, endpointNetworkId);

        var environmentVariables = app.ResourceAttributeValues
            .GetObject<Dictionary<string, ResourceEnvironmentVariableValue>>(
                EnvironmentVariablesCapabilityProvider.AttributeId) ?? [];
        Assert.Equal("development", environmentVariables["APP_ENV"].Value);
        var reference = Assert.Single(app.ResourceAttributeValues.GetObject<ResourceReference[]>(
            JavaAppResourceTypeProvider.Attributes.References) ?? []);
        Assert.Equal(ResourceReferenceRelationships.Reference, reference.Relationship);
        Assert.Equal(settings.EffectiveResourceId, reference.Value);
        Assert.Equal(ConfigurationStoreResourceTypeProvider.ResourceTypeId, reference.TypeId);
        Assert.NotNull(app.GetCapability<ResourceHealthCheckDefinitionSet>(
            ResourceHealthCheckCapabilityIds.HealthChecks));
        Assert.NotNull(app.GetCapability<ResourceLogSourceDefinitionSet>(
            ResourceLogSourceCapabilityIds.LogSources));

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 7, 2, 12, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildsJavaGradleAppDefinition()
    {
        var graph = new ResourceGraphBuilder();

        graph.AddJavaGradleApp("worker", "src/worker", "build/libs/worker.jar");

        var template = graph.BuildTemplate("java-gradle-app", environmentId: "local");

        var app = Assert.Single(template.Resources, resource =>
            resource.TypeId == JavaAppResourceTypeProvider.ResourceTypeId);
        Assert.Equal("application.java-app:worker", app.EffectiveResourceId);
        Assert.Equal(JavaAppBuildTools.Gradle, app.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.BuildTool].StringValue);
        Assert.Equal("build", app.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.BuildArguments].StringValue);
    }

    [Fact]
    public void ResourceGraphBuilder_BuildsJavaAppAsContainerDefinition()
    {
        var graph = new ResourceGraphBuilder();

        var app = graph
            .AddJavaMavenApp("api", "src/api", "target/app.jar", "clean package")
            .WithHttpEndpoint(
                port: 5185,
                targetPort: 8080,
                host: "localhost")
            .AsContainerApp(tag: "dev", dockerfile: "Dockerfile")
            .WithReplicas(2);

        var template = graph.BuildTemplate("java-container-app", environmentId: "local");

        var appDefinition = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == app.EffectiveResourceId);
        var hostDefinition = Assert.Single(template.Resources, resource =>
            resource.TypeId == ContainerHostResourceTypeProvider.ResourceTypeId);
        var hostNetwork = Assert.Single(template.Resources, resource =>
            resource.EffectiveResourceId == NetworkResourceDefinitionBuilderExtensions.DefaultNetworkResourceId);

        Assert.Equal(ContainerApplicationResourceTypeProvider.ResourceTypeId, appDefinition.TypeId);
        Assert.Equal(ContainerApplicationResourceTypeProvider.ProviderId, appDefinition.ProviderId);
        Assert.Equal("application.container-app:api", appDefinition.EffectiveResourceId);
        Assert.Equal("src/api", appDefinition.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.ProjectPath].StringValue);
        Assert.Equal("java", appDefinition.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.Command].StringValue);
        Assert.Equal("target/app.jar", appDefinition.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.ArtifactPath].StringValue);
        Assert.Equal(JavaAppBuildTools.Maven, appDefinition.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.BuildTool].StringValue);
        Assert.Equal("clean package", appDefinition.ResourceAttributeValues[
            JavaAppResourceTypeProvider.Attributes.BuildArguments].StringValue);
        Assert.Equal("cloudshell-java-api:dev", appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerImage].StringValue);
        Assert.Equal("src/api", appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerBuildContext].StringValue);
        Assert.Equal("Dockerfile", appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerDockerfile].StringValue);
        Assert.Equal(2, appDefinition.ResourceAttributeValues[
            ContainerApplicationResourceTypeProvider.Attributes.ContainerReplicas].IntegerValue);
        Assert.False(appDefinition.ResourceAttributeValues.ContainsKey(
            JavaAppResourceTypeProvider.Attributes.EndpointRequests));

        var endpoint = Assert.Single(appDefinition.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
            ContainerApplicationResourceTypeProvider.Attributes.EndpointRequests) ?? []);
        Assert.Equal("http", endpoint.Name);
        Assert.Equal(5185, endpoint.Port);
        Assert.Equal(8080, endpoint.TargetPort);
        Assert.NotNull(endpoint.Network);
        Assert.True(endpoint.Network!.TryGetResourceId(out var endpointNetworkId));
        Assert.Equal(hostNetwork.EffectiveResourceId, endpointNetworkId);

        var dependency = Assert.Single(appDefinition.StartupDependencies);
        Assert.True(dependency.TryGetDependsOnResourceId(out var dependencyId));
        Assert.Equal(hostDefinition.EffectiveResourceId, dependencyId);
        Assert.Equal(ContainerHostResourceTypeProvider.ResourceTypeId, dependency.TypeId);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsIdentityProvisioningDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddIdentityProvisioningResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();

        graph
            .AddIdentityProvisioning("built-in")
            .WithIdentityProvider("Built-in Identity")
            .WithIdentityProviderId("built-in")
            .WithProviderKind("built-in");

        var template = graph.BuildTemplate("identity", environmentId: "local");

        var identity = Assert.Single(template.Resources);
        Assert.Equal("cloudshell.identity-provisioning:built-in", identity.EffectiveResourceId);
        Assert.Equal(IdentityProvisioningResourceTypeProvider.ProviderId, identity.ProviderId);
        Assert.Equal("Built-in Identity", identity.ResourceAttributeValues[
            IdentityProvisioningResourceTypeProvider.Attributes.IdentityProvider].StringValue);
        Assert.Equal("built-in", identity.ResourceAttributeValues[
            IdentityProvisioningResourceTypeProvider.Attributes.IdentityProviderId].StringValue);
        Assert.Equal("built-in", identity.ResourceAttributeValues[
            IdentityProvisioningResourceTypeProvider.Attributes.ProviderKind].StringValue);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 18, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsExposureDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddContainerApplicationResourceType();
        services.AddContainerHostResourceType();
        services.AddNetworkResourceType();
        services.AddServiceResourceType();
        services.AddDnsZoneResourceType();
        services.AddNameMappingResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var api = graph
            .AddContainerApplication("application-topology-api")
            .WithImage("example/application-topology-api:1.0");
        var network = graph
            .AddNetwork("application-topology-local");
        var apiService = graph
            .AddService("application-topology-api-service")
            .DependsOnTarget(api)
            .DependsOnNetwork(network)
            .WithRoutingMode("logical");
        var zone = graph
            .AddDnsZone("application-topology-local")
            .WithZoneName("application-topology.cloudshell.local")
            .WithProvider("hosts-file");

        zone.MapHost(
            "api.application-topology.cloudshell.local",
            apiService,
            endpointName: "http",
            name: "application-topology-api-local");

        var template = graph.BuildTemplate("application-exposure", environmentId: "local");

        Assert.Equal(6, template.Resources.Count);
        Assert.Contains(template.Resources, resource =>
            resource.EffectiveResourceId == ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId);
        var service = Assert.Single(template.Resources, resource =>
            resource.TypeId == ServiceResourceTypeProvider.ResourceTypeId);
        var nameMapping = Assert.Single(template.Resources, resource =>
            resource.TypeId == NameMappingResourceTypeProvider.ResourceTypeId);
        Assert.Equal("cloudshell.service:application-topology-api-service", service.EffectiveResourceId);
        Assert.Equal("logical", service.ResourceAttributeValues[
            ServiceResourceTypeProvider.Attributes.RoutingMode].StringValue);
        Assert.Equal(
            [api.EffectiveResourceId, network.EffectiveResourceId],
            service.StartupDependencies.Select(reference => reference.Value));
        Assert.Equal("cloudshell.nameMapping:application-topology-api-local", nameMapping.EffectiveResourceId);
        Assert.Equal("api.application-topology.cloudshell.local", nameMapping.ResourceAttributeValues[
            NameMappingResourceTypeProvider.Attributes.HostName].StringValue);
        Assert.Equal("http", nameMapping.ResourceAttributeValues[
            NameMappingResourceTypeProvider.Attributes.TargetEndpointName].StringValue);
        Assert.Equal("Public", nameMapping.ResourceAttributeValues[
            NameMappingResourceTypeProvider.Attributes.Exposure].StringValue);
        Assert.Empty(nameMapping.StartupDependencyIds);
        Assert.Contains(nameMapping.ResourceDependencies, reference =>
            reference.Relationship == ResourceReferenceRelationships.BelongsTo &&
            reference.TypeId == DnsZoneResourceTypeProvider.ResourceTypeId &&
            reference.Value == zone.EffectiveResourceId);
        Assert.Contains(nameMapping.ResourceDependencies, reference =>
            reference.Relationship == ResourceReferenceRelationships.Reference &&
            reference.Value == apiService.EffectiveResourceId);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 19, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsDockerContainerAndLocalVolumeDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddDockerContainerResourceType();
        services.AddLocalVolumeResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();

        graph
            .AddDockerContainer("api")
            .WithImage("example/api:1.0")
            .WithRegistry("registry.local")
            .WithReplicas(2);
        graph
            .AddLocalVolume("data")
            .WithStorageMedium("local");

        var template = graph.BuildTemplate("docker-container", environmentId: "local");

        Assert.Equal(2, template.Resources.Count);
        var container = Assert.Single(template.Resources, resource =>
            resource.TypeId == DockerContainerResourceTypeProvider.ResourceTypeId);
        var volume = Assert.Single(template.Resources, resource =>
            resource.TypeId == LocalVolumeResourceTypeProvider.ResourceTypeId);
        Assert.Equal("docker.container:api", container.EffectiveResourceId);
        Assert.Equal("example/api:1.0", container.ResourceAttributeValues[
            DockerContainerResourceTypeProvider.Attributes.ContainerImage].StringValue);
        Assert.Equal("registry.local", container.ResourceAttributeValues[
            DockerContainerResourceTypeProvider.Attributes.ContainerRegistry].StringValue);
        Assert.Equal(2, container.ResourceAttributeValues[
            DockerContainerResourceTypeProvider.Attributes.ContainerReplicas].IntegerValue);
        Assert.Equal("storage.volume:data", volume.EffectiveResourceId);
        Assert.Equal("local", volume.ResourceAttributeValues[
            LocalVolumeResourceTypeProvider.Attributes.StorageMedium].StringValue);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 20, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsLoadBalancerAndHostConfigurationDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddDockerHostResourceType();
        services.AddContainerHostResourceType();
        services.AddContainerApplicationResourceType();
        services.AddLoadBalancerResourceType();
        services.AddSecretsVaultResourceType();
        services.AddHostConfigurationSourceResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var host = graph.AddDockerHost("engine");
        var certificates = graph
            .AddSecretsVault("edge-certificates")
            .WithSeed(seed => seed.Certificate(
                "EdgeTls",
                "local-development-certificate",
                contentType: "application/x-pem-file"));
        var target = graph
            .AddContainerApplication("api")
            .WithImage("example/api:1.0");

        graph
            .AddLoadBalancer("edge")
            .UseHost(host)
            .ExposeHttps(certificates.Certificate("EdgeTls"))
            .AddBackendTarget(target, ContainerApplicationResourceTypeProvider.ResourceTypeId)
            .WithProvider("traefik");
        graph
            .AddHostConfigurationSource("host-settings")
            .WithSource("host");

        var template = graph.BuildTemplate("infrastructure", environmentId: "local");

        Assert.Equal(6, template.Resources.Count);
        Assert.Contains(template.Resources, resource =>
            resource.EffectiveResourceId == ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId);
        var loadBalancer = Assert.Single(template.Resources, resource =>
            resource.TypeId == LoadBalancerResourceTypeProvider.ResourceTypeId);
        var hostConfiguration = Assert.Single(template.Resources, resource =>
            resource.TypeId == HostConfigurationSourceResourceTypeProvider.ResourceTypeId);
        Assert.Equal("cloudshell.loadBalancer:edge", loadBalancer.EffectiveResourceId);
        Assert.Equal("traefik", loadBalancer.ResourceAttributeValues[
            LoadBalancerResourceTypeProvider.Attributes.Provider].StringValue);
        var entrypoint = Assert.Single(loadBalancer.ResourceAttributeValues[
                LoadBalancerResourceTypeProvider.Attributes.Entrypoints]
            .ToObject<LoadBalancerEntrypointValue[]>()!);
        Assert.Equal("https", entrypoint.Name);
        Assert.Equal("secrets.vault:edge-certificates", entrypoint.CertificateRef?.VaultResourceId);
        Assert.Equal("EdgeTls", entrypoint.CertificateRef?.Name);
        Assert.Equal(host.EffectiveResourceId, loadBalancer.ResourceAttributeValues[
            LoadBalancerResourceTypeProvider.Attributes.HostResourceId].StringValue);
        Assert.Equal(
            [host.EffectiveResourceId, target.EffectiveResourceId],
            loadBalancer.StartupDependencies.Select(reference => reference.Value));
        Assert.Equal("configuration.host:host-settings", hostConfiguration.EffectiveResourceId);
        Assert.Equal("host", hostConfiguration.ResourceAttributeValues[
            HostConfigurationSourceResourceTypeProvider.Attributes.Source].StringValue);

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 26, 21, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    [Fact]
    public async Task ResourceGraphBuilder_BuildsHostNetworkingDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddLocalHostNetworkResourceType();
        services.AddVirtualNetworkResourceType();
        services.AddDotnetAppResourceType();
        services.AddResourceModelGraphServices();
        using var serviceProvider = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var hostNetwork = graph
            .AddLocalHostNetwork("host-local")
            .WithHostReadiness("ready")
            .WithNetworkingMode("localProxy");
        var api = graph
            .AddDotnetProject("api", "src/Api/Api.csproj")
            .UseLaunchSettings(false);

        var networkBuilder = graph
            .AddVirtualNetwork("app", isDefault: true)
            .DependsOn(hostNetwork)
            .DependsOn(api)
            .WithHostReadiness("providerRequired")
            .WithMappingProviders(hostNetwork);
        var publicEndpoint = networkBuilder.AddHttpEndpoint(
            "localhost",
            port: 5292,
            name: "api-public",
            exposure: "Public");
        networkBuilder.MapEndpoint(
            publicEndpoint,
            api,
            "http",
            hostNetwork,
            id: "mapping:api-public",
            name: "API public ingress");

        var template = graph.BuildTemplate("host-network", environmentId: "local");

        Assert.Equal(3, template.Resources.Count);
        var localHost = Assert.Single(template.Resources, resource =>
            resource.TypeId == LocalHostNetworkResourceTypeProvider.ResourceTypeId);
        var network = Assert.Single(template.Resources, resource =>
            resource.TypeId == VirtualNetworkResourceTypeProvider.ResourceTypeId);
        Assert.Equal("cloudshell.hostNetworking.local:host-local", localHost.EffectiveResourceId);
        Assert.Equal("ready", localHost.ResourceAttributeValues[
            LocalHostNetworkResourceTypeProvider.Attributes.HostReadiness].StringValue);
        Assert.Equal("localProxy", localHost.ResourceAttributeValues[
            LocalHostNetworkResourceTypeProvider.Attributes.NetworkingMode].StringValue);
        Assert.Equal("cloudshell.virtualNetwork:app", network.EffectiveResourceId);
        Assert.True(network.ResourceAttributeValues[
            VirtualNetworkResourceTypeProvider.Attributes.IsDefault].BooleanValue);
        Assert.Equal("providerRequired", network.ResourceAttributeValues[
            VirtualNetworkResourceTypeProvider.Attributes.HostReadiness].StringValue);
        Assert.Equal(hostNetwork.EffectiveResourceId, network.ResourceAttributeValues[
            VirtualNetworkResourceTypeProvider.Attributes.MappingProviders].StringValue);
        var endpoint = Assert.Single(network.ResourceAttributeValues.GetObject<NetworkingEndpointValue[]>(
            VirtualNetworkResourceTypeProvider.Attributes.Endpoints) ?? []);
        Assert.Equal("api-public", endpoint.Name);
        Assert.Equal("Http", endpoint.Protocol);
        Assert.Equal(5292, endpoint.TargetPort);
        Assert.Equal("Public", endpoint.Exposure);
        var endpointNetworkMapping = Assert.Single(
            network.ResourceAttributeValues.GetObject<NetworkingEndpointNetworkMappingValue[]>(
                VirtualNetworkResourceTypeProvider.Attributes.EndpointNetworkMappings) ?? []);
        Assert.Equal("http://localhost:5292", endpointNetworkMapping.Address);
        Assert.Equal("api-public", endpointNetworkMapping.SourceEndpointName);
        Assert.Equal("api-public", endpointNetworkMapping.Target.EndpointName);
        var endpointMapping = Assert.Single(
            network.ResourceAttributeValues.GetObject<NetworkingEndpointMappingValue[]>(
                VirtualNetworkResourceTypeProvider.Attributes.EndpointMappings) ?? []);
        Assert.Equal("mapping:api-public", endpointMapping.Id);
        Assert.Equal("api-public", endpointMapping.Source.EndpointName);
        Assert.Equal("http", endpointMapping.Target.EndpointName);
        Assert.Equal(
            [hostNetwork.EffectiveResourceId, api.EffectiveResourceId],
            network.StartupDependencies.Select(reference => reference.Value));

        var result = await serviceProvider
            .GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(
                template,
                new ResourceGraphCommitContext(
                    PrincipalId: "developer",
                    Timestamp: new DateTimeOffset(2026, 6, 27, 10, 0, 0, TimeSpan.Zero)));

        Assert.False(result.HasErrors, string.Join(" ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.True(result.IsCommitted);
    }

    private sealed class TestResourceIdConvention(string prefix) : IResourceIdConvention
    {
        public string CreateResourceId(ResourceIdConventionContext context) =>
            $"{prefix}/{context.TypeId}/{context.Name}";
    }

    private sealed record TestConfiguration(
        string AddressPrefix,
        bool Enabled);
}
