using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceManager;
using CloudShell.ControlPlane.ResourceManager.Orchestration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.Tests;

public sealed class DefaultContainerHostSettingsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "cloudshell-host-settings-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SettingsPersistAndConfigurationWinsWithoutReplacingSavedValues()
    {
        var store = CreateStore();
        Assert.Equal(new DefaultContainerHostSettings(), store.Get());
        Assert.True(store.Save(new(Endpoint: " ssh://saved.example.test ")).Succeeded);
        Assert.Equal("ssh://saved.example.test", CreateStore().Get().Endpoint);
        var configured = CreateStore(new Dictionary<string, string?>
        {
            ["CloudShell:Docker:Endpoint"] = "ssh://configured.example.test"
        });
        Assert.Equal("ssh://configured.example.test", configured.Get().Endpoint);
        Assert.Equal("ssh://saved.example.test", configured.Snapshot().Saved.Endpoint);
        Assert.Contains("Endpoint", configured.Snapshot().ConfiguredFields);
        var automatic = CreateStore(new Dictionary<string, string?>
        {
            ["CloudShell:Docker:Endpoint"] = " "
        });
        Assert.Null(automatic.Get().Endpoint);
        Assert.Equal("ssh://saved.example.test", automatic.Snapshot().Saved.Endpoint);
        Assert.True(configured.Save(new()).Succeeded);
        Assert.Equal("ssh://configured.example.test", configured.Get().Endpoint);
        Assert.Null(CreateStore().Get().Endpoint);
    }

    [Theory]
    [InlineData("ssh://user:password@host")]
    [InlineData("https://token@host")]
    [InlineData("tcp://host:2376?secret=value")]
    [InlineData("not an endpoint")]
    public void InvalidEndpointDoesNotChangeStoredSettings(string endpoint)
    {
        var store = CreateStore();
        Assert.False(store.Save(new(Endpoint: endpoint)).Succeeded);
        Assert.Null(CreateStore().Get().Endpoint);
    }

    [Fact]
    public void ConfiguredEndpointCredentialsAreNotReturnedInSettingsSnapshots()
    {
        var store = CreateStore(new Dictionary<string, string?>
        {
            ["CloudShell:Docker:Endpoint"] = "ssh://user:private-password@host"
        });
        var error = Assert.Throws<InvalidOperationException>(() => store.Snapshot());
        Assert.DoesNotContain("private-password", error.Message);
    }

    [Fact]
    public void ValidateAddressesAndSupportNonDockerDefaults()
    {
        var store = CreateStore();
        Assert.False(store.Save(new(ServiceHost: "https://invalid")).Succeeded);
        Assert.False(store.Save(new(PortBindAddress: "hostname")).Succeeded);
        Assert.False(store.Save(new(ContainerHostKind.Podman)).Succeeded);
        Assert.True(store.Save(new(ContainerHostKind.Podman, "unix:///run/podman.sock")).Succeeded);
        var plan = new ContainerHostCommandPlatform([], new ToolResolver(), defaultHostSettings: store).CreatePlan();
        Assert.Equal("podman", plan.Executable);
        Assert.Equal("unix:///run/podman.sock", plan.CreateStartInfo(["ps"]).Environment["CONTAINER_HOST"]);
    }

    [Fact]
    public void RuntimeReadsUpdatedDefaultsWithoutRestart()
    {
        var store = CreateStore();
        var platform = new ContainerHostCommandPlatform([], new ToolResolver(), defaultHostSettings: store);
        store.Save(new(Endpoint: "ssh://first.example.test"));
        Assert.Equal("http://first.example.test:8080", platform.CreatePlan().Connectivity.ServiceUrl("http", 8080));
        store.Save(new(Endpoint: "unix:///var/run/docker.sock"));
        Assert.Equal("127.0.0.1:8080:80", platform.CreatePlan().Connectivity.FormatPort(8080, 80));
    }

    [Fact]
    public void SavedDefaultsDoNotOverrideAnExplicitLocalHost()
    {
        var store = CreateStore();
        store.Save(new(Endpoint: "ssh://default.example.test"));
        var host = new ContainerHostResourceDefinitionBuilder("explicit-local")
            .UseDocker("unix:///var/run/docker.sock");
        var sql = CloudShell.ResourceModel.ResourceState.FromDefinition(
            new SqlServerResourceDefinitionBuilder("local").UseContainerHost(host).Build());
        var graph = new CloudShell.ResourceModel.ResourceGraphModel(
            new CloudShell.ResourceModel.InMemoryResourceStateProvider(
                [CloudShell.ResourceModel.ResourceState.FromDefinition(host.Build()), sql]));
        var platform = new ContainerHostCommandPlatform([], new ToolResolver(), graph: graph, defaultHostSettings: store);

        Assert.Equal("http://default.example.test:8080", platform.CreatePlan().Connectivity.ServiceUrl("http", 8080));
        var local = platform.CreatePlan(sql.EffectiveResourceId);
        Assert.Equal("http://localhost:8080", local.Connectivity.ServiceUrl("http", 8080));
        Assert.Equal("127.0.0.1:8080:80", local.Connectivity.FormatPort(8080, 80));
        Assert.Equal("unix:///var/run/docker.sock", local.CreateStartInfo(["ps"]).Environment["DOCKER_HOST"]);
    }

    [Fact]
    public async Task SettingsRequireConfigurationPermissionToSave()
    {
        var manager = new DefaultContainerHostSettingsManager(CreateStore(), new ReadOnlyAuthorization());
        Assert.NotNull(await manager.GetAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => manager.SaveAsync(new()));
    }

    [Fact]
    public async Task SettingsCannotRetargetActiveImplicitHostWorkloads()
    {
        var store = CreateStore();
        var active = new Resource("app:test", "test", "application", "test", "local", ResourceState.Running,
            [], "1.0", DateTimeOffset.UtcNow, ["cloudshell.container-host:default"]);
        var manager = new DefaultContainerHostSettingsManager(store, new AllowAllAuthorization(), new TestResources([active]));
        var result = await manager.SaveAsync(new(Endpoint: "ssh://different.example.test"));
        Assert.False(result.Succeeded);
        Assert.Null(store.Get().Endpoint);
        var stopped = new DefaultContainerHostSettingsManager(store, new AllowAllAuthorization(),
            new TestResources([active with { State = ResourceState.Stopped }]));
        Assert.True((await stopped.SaveAsync(new(Endpoint: "ssh://different.example.test"))).Succeeded);
    }

    private sealed class AllowAllAuthorization : ICloudShellAuthorizationService
    {
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) => true;
        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => true;
        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) => true;
    }

    private sealed class TestResources(IReadOnlyList<Resource> resources) : IResourceManagerStore
    {
        public IReadOnlyList<IResourceProvider> Providers => [];
        public IReadOnlyList<ResourceGroup> GetResourceGroups() => [];
        public IReadOnlyList<Resource> GetAvailableResources() => resources;
        public IReadOnlyList<Resource> GetResources() => resources;
        public IReadOnlyList<ResourceModelDiagnostic> GetResourceModelDiagnostics() => [];
        public ResourceClass? GetResourceTypeClass(string resourceType) => null;
        public Resource? GetResource(string id) => resources.FirstOrDefault(resource => resource.Id == id);
        public IReadOnlyList<Resource> GetChildren(string resourceId) => [];
        public ResourceGroup? GetGroupForResource(string resourceId) => null;
        public bool IsRegistered(string resourceId) => GetResource(resourceId) is not null;
    }

    private DefaultContainerHostSettingsStore CreateStore(Dictionary<string, string?>? settings = null) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(settings ?? []).Build(), new HostEnvironment(root));

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }

    private sealed class ToolResolver : IHostToolResolver
    {
        public bool IsAvailable(string executable) => true;
    }

    private sealed class ReadOnlyAuthorization : ICloudShellAuthorizationService
    {
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) => permission == CloudShellPermissions.ControlPlane.Read;
        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => false;
        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) => false;
    }

    private sealed class HostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "CloudShell.ControlPlane.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
