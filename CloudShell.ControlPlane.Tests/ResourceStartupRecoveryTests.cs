using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Extensions;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.ResourceManager;
using CloudShell.ControlPlane.ResourceManager.Identity;
using CloudShell.ControlPlane.ResourceManager.Orchestration;
using CloudShell.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.Tests;

public sealed class ResourceStartupRecoveryTests
{
    [Fact]
    public async Task SharedTagColorsPersistAndConcurrentUpdatesKeepBothTags()
    {
        var root = Path.Combine(Path.GetTempPath(), "cloudshell-tag-colors-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
            ResourceTagColorManager Create() => new(configuration, new Environment(root, "Development"), new Authorization());
            await Task.WhenAll(Create().SetAsync(new("production", "green")), Create().SetAsync(new("team: payments", "purple")));
            var restored = await Create().GetAsync();
            Assert.Equal("green", restored["production"]);
            Assert.Equal("purple", restored["team: payments"]);
            await Create().SetAsync(new("production", null));
            Assert.False((await Create().GetAsync()).ContainsKey("production"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task StopCanAbortAnInFlightStartAndPersistsStoppedIntent()
    {
        using var fixture = new Fixture("Development");
        using var host = fixture.Host();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new Provider
        {
            OnAction = async action =>
            {
                if (action.Kind == ResourceActionKind.Start)
                {
                    entered.SetResult();
                    await aborted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                }
                else if (action.Kind == ResourceActionKind.Stop) aborted.TrySetResult();
                return ResourceProcedureResult.Completed("OK");
            }
        };
        var store = host.GetRequiredService<EfCoreResourceStore>();
        await store.RegisterAsync(provider.Id, "worker");
        var (orchestration, _) = fixture.Services(host, provider);
        var start = orchestration.ExecuteActionAsync(provider.Resource, ResourceAction.Start, false, new Authorization());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await orchestration.ExecuteActionAsync(provider.Resource, ResourceAction.Stop, false, new Authorization()).WaitAsync(TimeSpan.FromSeconds(5));
        await start;
        Assert.False(Assert.Single(store.GetIntents()).ShouldRun);
    }

    [Fact]
    public async Task TagsPersistAcrossHostsAndClearingDoesNotRemoveIntent()
    {
        using var fixture = new Fixture("Development");
        using (var host = fixture.Host())
        {
            var store = host.GetRequiredService<EfCoreResourceStore>();
            await store.RegisterAsync("test", "worker");
            await store.SetTagsAsync("worker", new Dictionary<string,string> { ["team"] = "payments" });
            await store.SetIntentAsync("worker", true);
        }
        using (var host = fixture.Host())
        {
            var store = host.GetRequiredService<EfCoreResourceStore>();
            Assert.Equal("payments", store.GetRegistration("worker")!.Tags!["team"]);
            await store.SetTagsAsync("worker", new Dictionary<string,string>());
            Assert.Empty(store.GetRegistration("worker")!.Tags!);
            Assert.True(Assert.Single(store.GetIntents()).ShouldRun);
        }
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task PersistsIntentAcrossHosts_AdoptsSurvivors_AndHonorsStop(string environment)
    {
        using var fixture = new Fixture(environment);
        var provider = new Provider();
        using (var first = fixture.Host())
        {
            var store = first.GetRequiredService<EfCoreResourceStore>();
            await store.RegisterAsync(provider.Id, "worker");
            var (orchestration, _) = fixture.Services(first, provider);
            await orchestration.ExecuteActionAsync(provider.Resource, ResourceAction.Start, false, new Authorization());
            Assert.True(Assert.Single(store.GetIntents()).ShouldRun);
        }
        using (var replacement = fixture.Host())
        {
            var (orchestration, startup) = fixture.Services(replacement, provider);
            Assert.False((await startup.StartAutoStartDeclarationsAsync()).HasErrors);
            Assert.Equal(1, provider.Launches); // Already running; replay adopts rather than replaces.
            Assert.Equal(2, provider.Calls.Count);
            await orchestration.ExecuteActionAsync(provider.Resource, ResourceAction.Stop, false, new Authorization());
        }
        using (var stopped = fixture.Host())
        {
            var (_, startup) = fixture.Services(stopped, provider);
            Assert.False((await startup.StartAutoStartDeclarationsAsync()).HasErrors);
            Assert.Equal(ResourceState.Stopped, provider.Resource.State);
            Assert.Equal(1, provider.Launches);
            Assert.False(Assert.Single(stopped.GetRequiredService<EfCoreResourceStore>().GetIntents()).ShouldRun);
        }
    }

    [Fact]
    public async Task FailedStartRetainsIntent_AndCleanShutdownDoesNotEraseIt()
    {
        using var fixture = new Fixture("Production");
        var provider = new Provider { Fail = true };
        using (var host = fixture.Host())
        {
            await host.GetRequiredService<EfCoreResourceStore>().RegisterAsync(provider.Id, "worker");
            var (orchestration, _) = fixture.Services(host, provider);
            await Assert.ThrowsAsync<InvalidOperationException>(() => orchestration.ExecuteActionAsync(provider.Resource, ResourceAction.Start, false, new Authorization()));
            Assert.True(Assert.Single(host.GetRequiredService<EfCoreResourceStore>().GetIntents()).ShouldRun);
        }
        provider.Fail = false;
        using var next = fixture.Host();
        var (_, startup) = fixture.Services(next, provider);
        Assert.False((await startup.StartAutoStartDeclarationsAsync()).HasErrors);
        Assert.Equal(1, provider.Launches);
    }

    [Fact]
    public async Task UnsupportedRuntimeAndMissingProviderAreReportedWithoutStarting()
    {
        using var fixture = new Fixture("Production");
        using var host = fixture.Host();
        var store = host.GetRequiredService<EfCoreResourceStore>();
        await store.RegisterAsync("test", "worker");
        await store.SetIntentAsync("worker", true);
        await store.RegisterAsync("missing", "missing");
        await store.SetIntentAsync("missing", true);
        var provider = new Provider();
        var (_, startup) = fixture.Services(host, provider, allowed: false);
        var result = await startup.StartAutoStartDeclarationsAsync();
        Assert.Equal(2, result.ErrorCount);
        Assert.Empty(provider.Calls);
    }

    [Fact]
    public async Task DisabledRecoveryDoesNotReplay_AndRemovingRegistrationRemovesIntent()
    {
        using var fixture = new Fixture("Development");
        using var host = fixture.Host();
        var store = host.GetRequiredService<EfCoreResourceStore>();
        await store.SetIntentAsync("transient", true);
        Assert.Empty(store.GetIntents());
        await store.RegisterAsync("test", "worker");
        await store.SetIntentAsync("worker", true);
        var provider = new Provider();
        var (_, startup) = fixture.Services(host, provider, enabled: false);
        Assert.False((await startup.StartAutoStartDeclarationsAsync()).HasErrors);
        Assert.Empty(provider.Calls);
        await store.RemoveAsync("worker");
        Assert.Empty(store.GetIntents());
    }

    [Fact]
    public async Task StoppedDependencyBlocksRecovery_AndUnrelatedResourceStillStarts()
    {
        using var fixture = new Fixture("Production");
        using var host = fixture.Host();
        var store = host.GetRequiredService<EfCoreResourceStore>();
        var provider = new Provider();
        provider.Items.Add(provider.Resource with { Id = "dependent", Name = "dependent", DependsOn = ["worker"] });
        provider.Items.Add(provider.Resource with { Id = "independent", Name = "independent" });
        foreach (var item in provider.Items)
        {
            await store.RegisterAsync("test", item.Id, dependsOn: item.DependsOn);
            await store.SetIntentAsync(item.Id, item.Id != "worker");
        }
        var (_, startup) = fixture.Services(host, provider);
        Assert.True((await startup.StartAutoStartDeclarationsAsync()).HasErrors);
        Assert.Contains(("independent", ResourceActionKind.Start), provider.Calls);
        Assert.DoesNotContain(("worker", ResourceActionKind.Start), provider.Calls);
        Assert.DoesNotContain(("dependent", ResourceActionKind.Start), provider.Calls);
    }

    private sealed class Fixture(string environment) : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "cloudshell-startup-" + Guid.NewGuid().ToString("N"));
        public ServiceProvider Host()
        {
            Directory.CreateDirectory(root);
            var services = new ServiceCollection();
            services.AddOptions();
            services.AddCloudShellPersistence(new CloudShellPersistenceOptions { Provider = "Sqlite", ConnectionString = $"Data Source={Path.Combine(root, "resources.db")}" },
                new BuiltInIdentityPersistenceOptions { Provider = "Sqlite", ConnectionString = $"Data Source={Path.Combine(root, "identity.db")}" });
            var host = services.BuildServiceProvider();
            host.InitializeCloudShellDatabase(false);
            return host;
        }
        public (ResourceOrchestrationService, ResourceDeclarationStartupService) Services(ServiceProvider host, Provider provider, bool allowed = true, bool enabled = true)
        {
            var store = host.GetRequiredService<EfCoreResourceStore>();
            var declarations = new ResourceDeclarationStore();
            var identities = new ResourceIdentityProviderCatalog();
            var extensions = new CloudShellExtensionRegistry();
            var activation = new InMemoryCloudShellExtensionActivationStore();
            var manager = new ResourceManagerStore([provider], store, store, declarations, identities, extensions, activation);
            var selection = new ResourceOrchestratorSelectionStore(new Environment(root, environment), host.GetRequiredService<IOptionsMonitor<ResourceManagerOptions>>());
            var recovery = new ResourceStartupRecovery(store, allowed ? [new Policy()] : [], Options.Create(new ResourceStartupRecoveryOptions { Enabled = enabled }));
            return (new ResourceOrchestrationService([new DefaultResourceOrchestrator()], [], manager, store, declarations, selection, startupRecovery: recovery),
                new ResourceDeclarationStartupService([provider], [new DefaultResourceOrchestrator()], [], [], [], store, declarations, selection,
                    identities, new ResourceIdentityProvisioningService(declarations, store, identities, []), extensions, activation, startupRecovery: recovery));
        }
        public void Dispose() { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }
    private sealed class Policy : IResourceStartupRecoveryPolicy { public bool CanRecover(Resource resource) => true; }
    private sealed class Provider : IResourceProvider, IResourceProcedureProvider
    {
        public string Id => "test";
        public string DisplayName => "Test";
        public List<Resource> Items { get; } = [new("worker", "Worker", "application", "test", "local", ResourceState.Stopped, [], "1", DateTimeOffset.UtcNow, [], Actions: [ResourceAction.Start, ResourceAction.Stop])];
        public Resource Resource => Items[0];
        public bool Fail { get; set; }
        public Func<ResourceAction, Task<ResourceProcedureResult>>? OnAction { get; init; }
        public int Launches { get; private set; }
        public List<(string, ResourceActionKind)> Calls { get; } = [];
        public IReadOnlyList<Resource> GetResources() => Items.ToArray();
        public Task<ResourceProcedureResult> DeleteAsync(ResourceProcedureContext context, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ResourceProcedureResult> ExecuteActionAsync(ResourceProcedureContext context, ResourceAction action, CancellationToken cancellationToken = default)
        {
            if (OnAction is not null) return OnAction(action);
            if (Fail) throw new InvalidOperationException("failed");
            Calls.Add((context.Resource.Id, action.Kind));
            var index = Items.FindIndex(i => i.Id == context.Resource.Id);
            if (action.Kind == ResourceActionKind.Start && Items[index].State != ResourceState.Running) Launches++;
            Items[index] = Items[index] with { State = action.Kind == ResourceActionKind.Stop ? ResourceState.Stopped : ResourceState.Running };
            return Task.FromResult(ResourceProcedureResult.Completed("OK"));
        }
    }
    private sealed class Environment(string root, string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
    private sealed class Authorization : ICloudShellAuthorizationService
    {
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) => true;
        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => true;
        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) => true;
    }
}
