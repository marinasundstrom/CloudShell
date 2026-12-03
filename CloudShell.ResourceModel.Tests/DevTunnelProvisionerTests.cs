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
    [Fact]
    public async Task NetworkReconciliationDispatchesAuthoredExposureThroughRuntime()
    {
        var graph = new ResourceGraphBuilder();
        var tunnel = graph.AddDevTunnels("sharing");
        var network = graph.AddVirtualNetwork("remote");
        var target = new JavaScriptAppResourceDefinitionBuilder("api").WithHttpEndpoint(host: "localhost", port: 5000);
        var exposure = network.ExposeEndpoint("public", target, "http", tunnel);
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
        var networkResource = resources.Single(resource => resource.EffectiveResourceId == network.EffectiveResourceId);
        var provider = container.GetRequiredService<DevTunnelEndpointMappingProvisioner>();
        await provider.StartAsync(default);
        var reconciler = container.GetRequiredService<ResourceModelGraphEndpointMappingReconciler>();
        var diagnostics = await reconciler.ReconcileEndpointMappingsAsync(networkResource, new(networkResource, resources));
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error);
        Assert.Equal(1, runtime.Starts);
        Assert.Equal(exposure.MappingId, Assert.Single(provider.GetEndpointMappings()).Id);
        await provider.StopAsync(default);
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
        public ValueTask<IEndpointTunnelSession> StartAsync(Uri target, bool allowAnonymous, CancellationToken cancellationToken)
        {
            Starts++; Anonymous = allowAnonymous; Session = new();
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
