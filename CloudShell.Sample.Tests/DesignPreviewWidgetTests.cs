using CloudShell.ControlPlane.Providers;
using CloudShell.ResourceHost;
using Microsoft.Extensions.Configuration;

namespace CloudShell.Sample.Tests;

public sealed class DesignPreviewWidgetTests
{
    [Fact]
    public async Task HealthPreviewProvidesMixedResultsOnlyWhenEnabled()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["DesignPreview:Enabled"] = "true" }).Build();
        var resources = new SampleResourceProvider(configuration).GetResources();
        var evaluator = new DesignPreviewHealthEvaluator();
        var results = new List<CloudShell.Abstractions.ResourceManager.ResourceHealthCheckResult>();
        foreach (var resource in resources)
            foreach (var check in resource.ResourceHealthChecks)
                results.Add(await evaluator.EvaluateAsync(resource, check));
        Assert.Equal(6, results.Count);
        Assert.Equal(3, results.Select(result => result.Status).Distinct().Count());
        Assert.All(new SampleResourceProvider(new ConfigurationBuilder().Build()).GetResources(),
            resource => Assert.Empty(resource.ResourceHealthChecks));
    }

    [Fact]
    public async Task PreviewUsesRealUiTypesAndPopulatedDeterministicTelemetry()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["DesignPreview:Enabled"] = "true" }).Build();
        var resources = new SampleResourceProvider(configuration).GetResources();
        var server = Assert.Single(resources, resource => resource.EffectiveTypeId == SqlServerResourceTypeProvider.ResourceTypeId.ToString());
        Assert.Equal(7, resources.Count(resource => resource.ParentResourceId == server.Id));
        var broker = Assert.Single(resources, resource => resource.EffectiveTypeId == RabbitMQResourceTypeProvider.ResourceTypeId.ToString());
        var snapshot = await new DesignPreviewBrokerDashboardProvider().GetDashboardAsync(broker);
        Assert.True(snapshot.Succeeded);
        var topology = await new DesignPreviewBrokerDashboardProvider().GetTopologyAsync(broker);
        Assert.True(topology.Succeeded);
        Assert.Equal(snapshot.Queues.Select(queue => queue.Name), topology.Queues.Select(queue => queue.Name));
        Assert.Equal(4, topology.Exchanges.Count);
        Assert.All(topology.Bindings, binding =>
        {
            Assert.Contains(topology.Exchanges, exchange => exchange.Name == binding.Source);
            Assert.Contains(topology.Queues, queue => queue.Name == binding.Destination);
        });
        Assert.Equal(6, snapshot.Queues.Count);
        Assert.Equal(30, snapshot.Throughput.Count);
        Assert.Equal(snapshot.Queues.Sum(queue => queue.Messages), snapshot.Totals.Messages);
        Assert.Equal(snapshot.Totals.Messages, snapshot.Totals.MessagesReady + snapshot.Totals.MessagesUnacknowledged);
    }

    [Fact]
    public async Task PreviewDevicesKeepMutationsInMemoryAndScopeThemToTheirRegistry()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["DesignPreview:Enabled"] = "true" }).Build();
        var resources = new SampleResourceProvider(configuration).GetResources();
        var registry = Assert.Single(resources, resource => resource.EffectiveTypeId == DeviceRegistryResourceTypeProvider.ResourceTypeId.ToString());
        var manager = new DesignPreviewDeviceManager();
        var devices = await manager.ListDevicesAsync(registry);
        Assert.Equal(4, devices.Count);
        Assert.Equal(4, devices.Select(device => device.Presence).Distinct().Count());
        Assert.All(devices, device => Assert.NotEmpty(device.Twin.Reported.State));
        Assert.Empty(await manager.ListDevicesAsync(resources.First(resource => resource.Id != registry.Id)));

        var disabled = await manager.DisableDeviceAsync(registry, devices[0].Id, "Preview check");
        Assert.Equal("disabled", disabled.Status);
        Assert.Equal("Preview check", disabled.DisabledReason);
        Assert.Equal("active", (await manager.EnableDeviceAsync(registry, disabled.Id)).Status);
        Assert.Equal("active", (await new DesignPreviewDeviceManager().ListDevicesAsync(registry))[0].Status);
    }

    [Fact]
    public void PreviewIsOptIn()
    {
        var configuration = new ConfigurationBuilder().Build();
        Assert.Equal(3, new SampleResourceProvider(configuration).GetResources().Count);
    }
}
