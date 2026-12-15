using CloudShell.Abstractions.ResourceManager;
using CloudShell.ResourceHost;
using Microsoft.Extensions.Configuration;

namespace CloudShell.Sample.Tests;

public sealed class SampleLifecyclePreviewTests
{
    [Fact]
    public void ContainerPreviewIsOptInAndIncludesLinkedReplicas()
    {
        Assert.DoesNotContain(CreateProvider(0).GetResources(), resource => resource.EffectiveTypeId == "application.container-app");
        var provider = new SampleResourceProvider(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["DesignPreview:Enabled"] = "true" }).Build());
        var resources = provider.GetResources();
        var app = Assert.Single(resources.Where(resource => resource.EffectiveTypeId == "application.container-app"));
        var volumeId = Assert.Single(app.DependsOn);
        var volume = Assert.Single(resources.Where(resource => resource.Id == volumeId));
        Assert.Equal("cloudshell.volume", volume.EffectiveTypeId);
        Assert.Empty(volume.Endpoints);
        Assert.Empty(volume.ResourceActions);
        var replicas = resources.Where(resource => resource.ParentResourceId == app.Id).ToArray();
        Assert.Equal(3, replicas.Length);
        Assert.All(replicas, replica =>
        {
            Assert.Equal("runtime.container", replica.EffectiveTypeId);
            Assert.Equal("containerReplica", replica.ResourceAttributes[ResourceAttributeNames.RuntimeKind]);
            Assert.Equal(app.ResourceAttributes[ResourceAttributeNames.DeploymentRevision], replica.ResourceAttributes[ResourceAttributeNames.RuntimeRevision]);
        });
    }

    [Fact]
    public async Task ContainerPreviewMonitoringDistinguishesMissingReadingsFromZero()
    {
        var provider = new SampleResourceProvider(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["DesignPreview:Enabled"] = "true" }).Build());
        var monitoring = new DesignPreviewMonitoringProvider();
        var resources = provider.GetResources();
        var replicas = resources.Where(resource => resource.ParentResourceId == "sample:container-app").ToArray();
        Assert.All(replicas, replica => Assert.True(replica.HasCapability(ResourceCapabilityIds.Monitoring)));
        var snapshots = await Task.WhenAll(replicas.Select(replica => monitoring.GetMonitoringSnapshotAsync(replica)));
        Assert.Equal(2, snapshots.Count(snapshot => snapshot?.Status == "Available"));
        var missing = Assert.Single(snapshots.Where(snapshot => snapshot?.Status == "Unavailable"));
        Assert.Empty(missing!.Metrics);
        Assert.NotEmpty(missing.Message!);
        Assert.All(snapshots.Where(snapshot => snapshot?.Status == "Available"), snapshot =>
            Assert.All(snapshot!.Metrics, metric => Assert.True(metric.Value > 0)));
        var unrelated = resources.Single(resource => resource.Id == "sample:api");
        Assert.False(monitoring.CanMonitor(unrelated));
        Assert.Null(await monitoring.GetMonitoringSnapshotAsync(unrelated));
    }

    [Fact]
    public async Task AbortStartupKeepsResourceStoppedAndAllowsRetry()
    {
        var provider = CreateProvider(120000);
        var starting = provider.ExecuteActionAsync(Context(provider), ResourceAction.Start);
        var resource = Worker(provider);
        Assert.Equal(ResourceState.Starting, resource.State);
        var abort = Assert.Single(resource.ResourceActions);
        Assert.Equal(ResourceActionKind.Stop, abort.Kind);
        Assert.Equal("Abort startup", abort.DisplayName);
        await provider.ExecuteActionAsync(Context(provider), abort);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        Assert.Equal(ResourceState.Stopped, Worker(provider).State);
        var retry = provider.ExecuteActionAsync(Context(provider), ResourceAction.Start);
        Assert.Equal(ResourceState.Starting, Worker(provider).State);
        await provider.ExecuteActionAsync(Context(provider), ResourceAction.Stop);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => retry);
        Assert.Equal(ResourceState.Stopped, Worker(provider).State);
    }

    [Fact]
    public async Task DefaultSampleStillStartsImmediately()
    {
        var provider = CreateProvider(0);
        await provider.ExecuteActionAsync(Context(provider), ResourceAction.Start);
        Assert.Equal(ResourceState.Running, Worker(provider).State);
    }

    private static SampleResourceProvider CreateProvider(int delay) => new(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["DesignPreview:StartupDelayMilliseconds"] = delay.ToString() }).Build());
    private static Resource Worker(SampleResourceProvider provider) => provider.GetResources().Single(r => r.Id == "sample:worker");
    private static ResourceProcedureContext Context(SampleResourceProvider provider) => new(Worker(provider), null, null, null!);
}
