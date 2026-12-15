using CloudShell.Abstractions.Hosting;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.Extensions.DependencyInjection;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using ManagerResource = CloudShell.Abstractions.ResourceManager.Resource;
using ManagerState = CloudShell.Abstractions.ResourceManager.ResourceState;

namespace CloudShell.ResourceModel.Tests;

public sealed class DevTunnelProvisionerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NetworkReconciliationDispatchesAuthoredExposureThroughRuntime(bool standaloneNetwork)
    {
        var graph = new ResourceGraphBuilder();
        var tunnel = graph.AddDevTunnels("sharing");
        var network = graph.AddVirtualNetwork("remote");
        var target = new JavaScriptAppResourceDefinitionBuilder("api").WithProjectPath("/tmp/cloudshell-tunnel-test-app").WithHttpEndpoint(host: "localhost", port: 5000);
        var exposure = network.ExposeEndpoint("public", target, "http", tunnel);
        if (standaloneNetwork) tunnel.ExposeEndpoint(target, "http");
        var states = new IResourceDefinitionBuilder[] { tunnel, network, target }.Select(builder =>
        {
            var attributes = (IResourceDefinitionAttributeBuilder)builder;
            return new CloudShell.ResourceModel.ResourceState(builder.Name, builder.ResourceTypeId,
                ResourceId: builder.EffectiveResourceId, ProviderId: builder.ResourceProviderId,
                Attributes: new ResourceAttributeValueMap(attributes.AttributeValues));
        }).ToArray();
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph(states);
        services.AddJavaScriptAppResourceType();
        var runtime = new FakeRuntime();
        services.AddSingleton<IEndpointTunnelRuntime>(runtime);
        services.AddCloudShellControlPlane().UseDevTunnels();
        await using var container = services.BuildServiceProvider();
        var resolver = container.GetRequiredService<ResourceResolver>();
        var resources = states.Select(state => resolver.Resolve(state)).ToArray();
        var networkResource = resources.Single(resource => resource.EffectiveResourceId == (standaloneNetwork ? tunnel.EffectiveResourceId : network.EffectiveResourceId));
        var provider = container.GetRequiredService<DevTunnelEndpointMappingProvisioner>();
        await provider.StartAsync(default);
        var reconciler = container.GetRequiredService<ResourceModelGraphEndpointMappingReconciler>();
        var diagnostics = await reconciler.ReconcileEndpointMappingsAsync(networkResource, new(networkResource, resources));
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error);
        Assert.Equal(1, runtime.Starts);
        var observed = Assert.Single(provider.GetEndpointMappings());
        Assert.Equal(standaloneNetwork ? $"{tunnel.EffectiveResourceId}:exposure:public" : exposure.MappingId, observed.Id);
        Assert.Equal(networkResource.EffectiveResourceId, observed.NetworkResourceId);
        if (standaloneNetwork)
        {
            Assert.Equal("network", networkResource.Type.ClassId.ToString());
            Assert.True(networkResource.Capabilities.Has(VirtualNetworkResourceTypeProvider.Capabilities.NetworkingVirtualNetwork));
            Assert.True(new VirtualNetworkReconcileEndpointMappingsOperationProvider(reconciler: reconciler).CanHandle(
                networkResource, networkResource.Operations.Resolve(VirtualNetworkResourceTypeProvider.Operations.ReconcileEndpointMappings)));
        }
        await provider.StopAsync(default);
    }

    [Fact]
    public async Task StandaloneTunnelTemplateAppliesAndProjectsAsNetwork()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddJavaScriptAppResourceType();
        var runtime = new FakeRuntime();
        services.AddSingleton<IEndpointTunnelRuntime>(runtime);
        services.AddCloudShellControlPlane().UseDevTunnels();
        services.AddResourceModelGraphServices();
        services.AddResourceModelGraphProcedureProvider("resource-model", "Resource model");
        await using var container = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var target = new JavaScriptAppResourceDefinitionBuilder("api").WithProjectPath("/tmp/cloudshell-tunnel-test-app").WithHttpEndpoint(host: "localhost", port: 5000);
        graph.Add(target);
        var tunnel = graph.AddDevTunnels("sharing");
        var exposure = tunnel.ExposeEndpoint(target, "http");
        var result = await container.GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(graph.BuildTemplate("tunnel"), new ResourceGraphCommitContext(PrincipalId: "developer"));
        Assert.False(result.HasErrors, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.True(result.IsCommitted);
        var projected = container.GetServices<IResourceProvider>().SelectMany(provider => provider.GetResources())
            .First(resource => resource.Id == tunnel.EffectiveResourceId);
        Assert.Equal(CloudShell.Abstractions.ResourceManager.ResourceClass.Network, projected.ResourceClass);
        Assert.Equal(exposure.MappingId, Assert.Single(projected.ResourceEndpointMappings).Id);
        Assert.Contains(projected.ResourceActions, action => action.Id == "reconcileEndpointMappings");
        var resolution = await container.GetRequiredService<ResourceModelGraphResourceResolver>()
            .ResolveOperationAsync(tunnel.EffectiveResourceId, VirtualNetworkResourceTypeProvider.Operations.ReconcileEndpointMappings);
        Assert.False(resolution.HasErrors);
        var operation = Assert.IsAssignableFrom<IResourceOperationExecutorProjection>(resolution.Operation);
        var execution = await operation.ExecuteAsync();
        Assert.DoesNotContain(execution.Diagnostics, diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error);
        Assert.Equal(1, runtime.Starts);
    }

    [Fact]
    public async Task MultipleMappingsStartStopAndRestartWithoutChangingDefinitions()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph();
        services.AddJavaScriptAppResourceType();
        var runtime = new FakeRuntime();
        services.AddSingleton<IEndpointTunnelRuntime>(runtime);
        services.AddCloudShellControlPlane().UseDevTunnels();
        services.AddResourceModelGraphServices();
        services.AddResourceModelGraphProcedureProvider("resource-model", "Resource model");
        await using var container = services.BuildServiceProvider();
        var graph = new ResourceGraphBuilder();
        var target = new JavaScriptAppResourceDefinitionBuilder("api").WithProjectPath("/tmp/app").WithHttpEndpoint(host: "localhost", port: 5000);
        var other = new JavaScriptAppResourceDefinitionBuilder("other").WithProjectPath("/tmp/other").WithHttpEndpoint(host: "localhost", port: 5001);
        graph.Add(target); graph.Add(other);
        var tunnel = graph.AddDevTunnels("sharing");
        var first = tunnel.ExposeEndpoint(target, "http");
        var second = tunnel.ExposeEndpoint(other, "http");
        Assert.NotEqual(first.MappingId, second.MappingId);
        Assert.Equal(first.MappingId, tunnel.ExposeEndpoint(target, "http").MappingId);
        var applied = await container.GetRequiredService<ResourceModelGraphDefinitionApplyService>()
            .ApplyTemplateAsync(graph.BuildTemplate("multiple"), new ResourceGraphCommitContext(PrincipalId: "developer"));
        Assert.False(applied.HasErrors);
        var resolver = container.GetRequiredService<ResourceModelGraphResourceResolver>();
        var sessions = container.GetRequiredService<DevTunnelEndpointMappingProvisioner>();
        async Task Execute(string id)
        {
            var resolution = await resolver.ResolveOperationAsync(tunnel.EffectiveResourceId, ResourceOperationId.Create(id));
            Assert.False(resolution.HasErrors);
            var result = await Assert.IsAssignableFrom<IResourceOperationExecutorProjection>(resolution.Operation).ExecuteAsync();
            Assert.DoesNotContain(result.Diagnostics, d => d.Severity == ResourceDefinitionDiagnosticSeverity.Error);
        }
        await Execute("startTunnel");
        Assert.Equal(2, sessions.GetEndpointMappings().Count);
        await Execute("startTunnel");
        Assert.Equal(2, runtime.Starts);
        await Execute("stopTunnel");
        Assert.Empty(sessions.GetEndpointMappings());
        Assert.All(runtime.Sessions, session => Assert.True(session.Disposed));
        await Execute("stopTunnel");
        await Execute("startTunnel");
        Assert.Equal(4, runtime.Starts);
        Assert.Equal(2, sessions.GetEndpointMappings().Count);
        await Execute("stopTunnel");
    }

    [Fact]
    public void ImplicitExposureNamesDoNotOverwriteExplicitNames()
    {
        var tunnel = new DevTunnelResourceDefinitionBuilder("sharing");
        var target = new JavaScriptAppResourceDefinitionBuilder("api");
        var other = new JavaScriptAppResourceDefinitionBuilder("other");
        var explicitMapping = tunnel.ExposeEndpoint(target, "http", "public");
        var reservedName = tunnel.ExposeEndpoint(target, "admin", "public-2");
        var implicitMapping = tunnel.ExposeEndpoint(other, "http");
        Assert.NotEqual(explicitMapping.MappingId, implicitMapping.MappingId);
        Assert.NotEqual(reservedName.MappingId, implicitMapping.MappingId);
        Assert.EndsWith(":public-3", implicitMapping.MappingId);
    }

    [Fact]
    public void MicrosoftAdapterDoesNotClaimAnotherTunnelProvider()
    {
        using var provider = new DevTunnelEndpointMappingProvisioner(new FakeRuntime(),
            new ResourceGraphModel(new InMemoryResourceStateProvider([])));
        var context = Context();
        Assert.True(provider.CanProvisionEndpointMapping(context));
        Assert.False(provider.CanProvisionEndpointMapping(context with
        {
            ProviderResource = context.ProviderResource with { Provider = "example.ngrok" }
        }));
    }

    [Fact]
    public async Task RepeatedRegistrationKeepsOneObservationSource()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph([]);
        services.AddCloudShellControlPlane().UseDevTunnels().UseDevTunnels();
        await using var provider = services.BuildServiceProvider();
        Assert.Single(provider.GetServices<IResourceEndpointMappingObservationSource>());
        Assert.Single(provider.GetServices<IResourceEndpointMappingProvisioner>());
    }

    [Fact]
    public void ObservationsAreAddedToResourceProjectionWithoutReplacingLocalEndpoints()
    {
        var services = new ServiceCollection();
        services.AddInMemoryResourceModelGraph([new CloudShell.ResourceModel.ResourceState(
            "api", JavaScriptAppResourceTypeProvider.ResourceTypeId, ResourceId: "app:api",
            Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
            {
                [JavaScriptAppResourceTypeProvider.Attributes.EndpointRequests] = ResourceAttributeValue.FromObject(new[]
                { new NetworkingEndpointRequestValue("http", "http", Host: "localhost", Port: 5000) })
            })]);
        services.AddJavaScriptAppResourceType();
        services.AddSingleton<IResourceEndpointMappingObservationSource>(new TestObservations());
        services.AddCloudShellControlPlane().UseResourceGraphIntegration();
        using var provider = services.BuildServiceProvider();
        var resource = Assert.Single(provider.GetServices<IResourceProvider>().SelectMany(source => source.GetResources()));
        Assert.Contains(resource.ResourceEndpointNetworkMappings, mapping => mapping.Id == "public-api");
        Assert.Contains(resource.ResourceEndpointNetworkMappings, mapping => mapping.Address.Contains("localhost:5000"));
    }

    private sealed class TestObservations : IResourceEndpointMappingObservationSource
    {
        public IReadOnlyList<ResourceEndpointNetworkMapping> GetEndpointMappings() =>
            [new("public-api", "Public API", new("app:api", "http"), "https://test.devtunnels.ms/",
                ResourceExposureScope.Public, "network:remote", "provider:tunnel")];
    }

    [Fact]
    public async Task ReconcileIsIdempotentAndShutdownWithdrawsAndDisposesSession()
    {
        var runtime = new FakeRuntime();
        using var provider = new DevTunnelEndpointMappingProvisioner(runtime,
            new ResourceGraphModel(new InMemoryResourceStateProvider([])));
        await provider.StartAsync(default);
        var context = Context();
        await provider.ProvisionEndpointMappingAsync(context);
        await provider.ProvisionEndpointMappingAsync(context);
        Assert.Equal(1, runtime.Starts);
        var observation = Assert.Single(provider.GetEndpointMappings());
        Assert.Equal(context.Mapping.Target, observation.Target);
        Assert.Equal(context.NetworkResource.Id, observation.NetworkResourceId);
        Assert.False(runtime.Anonymous);
        runtime.Session.Running = false;
        Assert.Empty(provider.GetEndpointMappings());
        await provider.StopAsync(default);
        Assert.True(runtime.Session.Disposed);
        Assert.Empty(provider.GetEndpointMappings());
    }

    [Fact]
    public async Task StopBeforeWorkerStartsDisposesProvisionedSession()
    {
        var runtime = new FakeRuntime();
        using var provider = new DevTunnelEndpointMappingProvisioner(runtime,
            new ResourceGraphModel(new InMemoryResourceStateProvider([])));
        await provider.ProvisionEndpointMappingAsync(Context());

        await provider.StopAsync(default);
        await provider.StopAsync(default);

        Assert.True(runtime.Session.Disposed);
        Assert.Empty(provider.GetEndpointMappings());
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ProvisionEndpointMappingAsync(Context()));
    }

    [Fact]
    public async Task ChangingAccessReplacesOwnedSession()
    {
        var runtime = new FakeRuntime();
        using var provider = new DevTunnelEndpointMappingProvisioner(runtime,
            new ResourceGraphModel(new InMemoryResourceStateProvider([])));
        await provider.StartAsync(default);
        await provider.ProvisionEndpointMappingAsync(Context());
        var previous = runtime.Session;
        await provider.ProvisionEndpointMappingAsync(Context(true));
        Assert.True(previous.Disposed);
        Assert.True(runtime.Anonymous);
        Assert.Equal(2, runtime.Starts);
        await provider.StopAsync(default);
    }

    [Fact]
    public async Task RemovingGraphMappingStopsOwnedSession()
    {
        var runtime = new FakeRuntime();
        using var provider = new DevTunnelEndpointMappingProvisioner(runtime,
            new ResourceGraphModel(new InMemoryResourceStateProvider([])));
        await provider.ProvisionEndpointMappingAsync(Context());
        await provider.StartAsync(default);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!runtime.Session.Disposed) await Task.Delay(25, timeout.Token);
        Assert.Empty(provider.GetEndpointMappings());
        await provider.StopAsync(default);
    }

    [Fact]
    public async Task PrivateFrontendCannotStartPublicTunnel()
    {
        var runtime = new FakeRuntime();
        using var provider = new DevTunnelEndpointMappingProvisioner(runtime,
            new ResourceGraphModel(new InMemoryResourceStateProvider([])));
        var context = Context();
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.ProvisionEndpointMappingAsync(
            context with { SourceEndpoint = context.SourceEndpoint with { Exposure = ResourceExposureScope.Private } }));
        Assert.Equal(0, runtime.Starts);
    }

    private static ResourceEndpointMappingProvisioningContext Context(bool anonymous = false)
    {
        var network = ResourceFor("network:remote");
        var target = ResourceFor("app:api");
        var provider = ResourceFor("provider:tunnel") with
        {
            TypeId = DevTunnelResourceTypeProvider.ResourceTypeId.ToString(),
            Provider = DevTunnelResourceTypeProvider.ProviderId,
            Capabilities = [new("networking.developmentTunnel")],
            Attributes = new Dictionary<string, string> { [DevTunnelResourceTypeProvider.Attributes.AllowAnonymous.ToString()] = anonymous.ToString() }
        };
        return new(network, new(network.Id, network.Name),
            new("public-api", "Public API", new(network.Id, "public"), new(target.Id, "http"), network.Id, provider.Id),
            ResourceEndpoint.Contract("public", "https", ResourceExposureScope.Public),
            target, ResourceEndpoint.Contract("http", "http", ResourceExposureScope.Local), provider, null!,
            TargetEndpointNetworkMapping: ResourceEndpointNetworkMapping.ForEndpoint(target.Id, "http", "http://localhost:5000/"));
    }
    private static ManagerResource ResourceFor(string id) =>
        new(id, id, "test", "test", "local", ManagerState.Running, [], "1", DateTimeOffset.UtcNow, []);

    private sealed class FakeRuntime : IEndpointTunnelRuntime
    {
        public int Starts;
        public bool Anonymous;
        public FakeSession Session = new();
        public List<FakeSession> Sessions = [];
        public ValueTask<IEndpointTunnelSession> StartAsync(Uri target, bool allowAnonymous, CancellationToken cancellationToken)
        {
            Starts++; Anonymous = allowAnonymous; Session = new(); Sessions.Add(Session);
            return ValueTask.FromResult<IEndpointTunnelSession>(Session);
        }
    }
    private sealed class FakeSession : IEndpointTunnelSession
    {
        public bool Running = true;
        public bool Disposed;
        public Uri PublicAddress => new("https://test.devtunnels.ms/");
        public bool IsRunning => Running && !Disposed;
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }
}
