using CloudShell.ControlPlane.Providers;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ResourceModel.Tests;

public sealed class ResourceWebAppContainerRuntimeTests
{
    [Fact]
    public async Task Start_ProjectsProviderConfigurationIntoOwnedContainer()
    {
        var definitionsDirectory = Path.Combine(
            Path.GetTempPath(),
            $"cloudshell-container-runtime-test-{Guid.NewGuid():N}");
        var containerHost = new RecordingContainerHostRuntime();
        await using var runtime = new ResourceWebAppContainerRuntime(containerHost, new("office", "Production"));
        var resource = new ResourceResolver(
            [ConfigurationStoreResourceTypeProvider.ClassDefinition],
            [new ConfigurationStoreResourceTypeProvider().TypeDefinition])
            .Resolve(new ResourceState(
                "settings",
                ConfigurationStoreResourceTypeProvider.ResourceTypeId,
                Attributes: new Dictionary<ResourceAttributeId, string>
                {
                    [ConfigurationStoreResourceTypeProvider.Attributes.Endpoint] =
                        "http://localhost:55138"
                }));

        try
        {
            var diagnostics = await runtime.ExecuteAsync(
                resource,
                "start",
                ConfigurationStoreResourceTypeProvider.Attributes.Endpoint,
                new ResourceWebAppContainerOptions(
                    "cloudshell/configuration-store:test",
                    "configuration-store",
                    "CloudShell__ConfigurationStoreService__DefinitionsPath",
                    "CloudShell__ConfigurationStoreService__ResourceId",
                    "configuration-stores.json",
                    TimeSpan.FromMilliseconds(1))
                {
                    DefinitionsDirectory = definitionsDirectory,
                    EnvironmentVariables = new Dictionary<string, string>
                    {
                        ["Authentication__BuiltInAuthority__Enabled"] = "true"
                    }
                },
                (definition, endpoint) => new
                {
                    id = definition.EffectiveResourceId,
                    endpoint
                },
                "configuration.store",
                "Configuration Store");

            Assert.Contains(
                diagnostics,
                diagnostic => diagnostic.Code == "configuration.store.serviceNotReady");
            var specification = Assert.IsType<ContainerHostContainerSpec>(containerHost.Container);
            Assert.Equal("backing-service", specification.Labels?[ContainerHostRuntimeLabels.Role]);
            Assert.Equal("cloudshell/configuration-store:test", specification.Image);
            Assert.Equal(
                ResourceContainerNames.Create(resource.EffectiveResourceId, resource.Name, "Production", "configuration-store", instanceId: "office"),
                specification.Name);
            Assert.Equal(
                "http://0.0.0.0:8080",
                specification.EnvironmentVariables!["ASPNETCORE_URLS"]);
            Assert.Equal(
                "/cloudshell/definitions/configuration-stores.json",
                specification.EnvironmentVariables[
                    "CloudShell__ConfigurationStoreService__DefinitionsPath"]);
            Assert.Equal(
                resource.EffectiveResourceId,
                specification.EnvironmentVariables[
                    "CloudShell__ConfigurationStoreService__ResourceId"]);
            var port = Assert.Single(specification.PublishedPorts!);
            Assert.Equal("127.0.0.1", port.HostAddress);
            Assert.Equal(55138, port.HostPort);
            Assert.Equal(8080, port.ContainerPort);
            var mount = Assert.Single(specification.Mounts!);
            Assert.True(mount.ReadOnly);
            Assert.Equal("/cloudshell/definitions", mount.Target);
            Assert.True(File.Exists(Path.Combine(mount.Source, "configuration-stores.json")));
            Assert.Equal(specification.Name, containerHost.RemovedContainer?.ContainerName);
        }
        finally
        {
            if (Directory.Exists(definitionsDirectory))
            {
                Directory.Delete(definitionsDirectory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("legacy")]
    [InlineData("renamed")]
    [InlineData("conflict")]
    [InlineData("unavailable")]
    [InlineData("foreign")]
    [InlineData("foreign-scope")]
    [InlineData("missing-scope")]
    public async Task StopDiscoversOwnedBackingContainersBeforeRemovingAnything(string scenario)
    {
        var resource = new ResourceResolver([ConfigurationStoreResourceTypeProvider.ClassDefinition],
            [new ConfigurationStoreResourceTypeProvider().TypeDefinition])
            .Resolve(new ResourceState("settings", ConfigurationStoreResourceTypeProvider.ResourceTypeId));
        var scope = new ResourceEnvironmentScope("office", "Production");
        var current = ResourceContainerNames.Create(resource.EffectiveResourceId, resource.Name, scope.EnvironmentId,
            "configuration-store", instanceId: scope.InstanceId);
        var existing = scenario == "renamed"
            ? ResourceContainerNames.Create(resource.EffectiveResourceId, "previous-name", scope.EnvironmentId,
                "configuration-store", instanceId: scope.InstanceId)
            : "cloudshell-configuration-store-configuration-store-settings";
        var host = new RecordingContainerHostRuntime
        {
            Names = scenario == "conflict" ? [existing, current] : [existing],
            DiscoveryError = scenario == "unavailable" ? "host unavailable" : null,
            Inspection = scenario == "foreign" ? new(null, "not owned") :
                new(new("container-id", ContainerHostContainerState.Running, scenario == "missing-scope" ? new Dictionary<string, string>() : new Dictionary<string, string>
                {
                    ["cloudshell.instance.id"] = scenario == "foreign-scope" ? "another-office" : scope.InstanceId,
                    ["cloudshell.environment.id"] = scope.EnvironmentId
                }, new Dictionary<string, ContainerHostNetworkAttachment>()))
        };
        await using var runtime = new ResourceWebAppContainerRuntime(host, scope);
        var result = await runtime.ExecuteAsync(resource, "stop", ConfigurationStoreResourceTypeProvider.Attributes.Endpoint,
            new("image", "configuration-store", "definitions", "resource", "test.json", TimeSpan.Zero),
            (_, _) => new { }, "test", "Configuration Store");
        if (scenario is "legacy" or "renamed")
        {
            Assert.Empty(result);
            Assert.Equal(existing, host.RemovedContainer?.ContainerName);
        }
        else
        {
            Assert.NotEmpty(result);
            Assert.Null(host.RemovedContainer);
        }
        Assert.Null(host.Container);
    }

    private sealed class RecordingContainerHostRuntime : IContainerHostRuntime
    {
        public ContainerHostContainerSpec? Container { get; private set; }
        public string[] Names { get; set; } = [];
        public string? DiscoveryError { get; set; }
        public ContainerHostInspectionResult Inspection { get; set; } = new(null, "not found");
        public List<ContainerHostRuntimeHandle> Inspected { get; } = [];
        public Task<ContainerHostNameListResult> ListContainerNamesAsync(string ownerResourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ContainerHostNameListResult(Names, DiscoveryError));

        public ContainerHostRuntimeHandle? RemovedContainer { get; private set; }

        public Task<ContainerHostOperationResult> RunContainerAsync(
            ContainerHostContainerSpec container,
            CancellationToken cancellationToken = default)
        {
            Container = container;
            return Task.FromResult(new ContainerHostOperationResult(0, "container-id", string.Empty));
        }

        public Task<ContainerHostInspectionResult> InspectContainerAsync(
            ContainerHostRuntimeHandle handle,
            CancellationToken cancellationToken = default)
        {
            Inspected.Add(handle);
            return Task.FromResult(Inspection);
        }

        public Task<ContainerHostOperationResult> RemoveContainerAsync(
            ContainerHostRuntimeHandle handle,
            CancellationToken cancellationToken = default)
        {
            RemovedContainer = handle;
            return Task.FromResult(new ContainerHostOperationResult(0, string.Empty, string.Empty));
        }

        public Task<ContainerHostOperationResult> EnsureNetworkAsync(
            ContainerHostNetworkSpec network,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ContainerHostOperationResult> RemoveNetworkAsync(
            ContainerHostNetworkSpec network,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ContainerHostOperationResult> StartContainerAsync(
            ContainerHostRuntimeHandle handle,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ContainerHostOperationResult> ExecuteContainerAsync(
            ContainerHostRuntimeHandle handle,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ContainerHostOperationResult> ReadContainerLogsAsync(
            ContainerHostLogRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
