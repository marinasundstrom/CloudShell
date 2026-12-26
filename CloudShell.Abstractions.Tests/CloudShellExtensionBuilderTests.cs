using CloudShell.Abstractions.Authorization;
using CloudShell.Hosting.Shell;
using CloudShell.Abstractions.Extensions;
using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.Abstractions.Tests;

public sealed class CloudShellExtensionBuilderTests
{
    [Fact]
    public void AdministrationRecognizesTransitiveControlPlaneDependenciesOnlyInSharedHosts()
    {
        var services = new ServiceCollection();
        var ui = services.AddCloudShellUi();
        ui.AddExtension(new CapabilityExtension("base", ["one"], []), CloudShellExtensionActivationPolicy.UserManaged);
        ui.AddExtension(new CapabilityExtension("middle", ["two"], ["ONE"]), CloudShellExtensionActivationPolicy.UserManaged);
        ui.AddExtension(new CapabilityExtension("resource", [], ["two"], true), CloudShellExtensionActivationPolicy.UserManaged);
        ui.AddExtension(new CapabilityExtension("layout", [], []), CloudShellExtensionActivationPolicy.UserManaged);
        using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<CloudShellExtensionRegistry>();
        Assert.All(registry.Extensions, extension => Assert.False(registry.AffectsControlPlane(extension)));
        services.AddCloudShellControlPlane();
        Assert.Equal([true, true, true, false], registry.Extensions.Select(registry.AffectsControlPlane));

        var catalog = new ShellCatalog(registry, new InMemoryCloudShellExtensionActivationStore());
        var shared = new CloudShellExtensionStatus(registry.Extensions[0], CloudShellExtensionStatusKind.Enabled, null);
        var layout = new CloudShellExtensionStatus(registry.Extensions[3], CloudShellExtensionStatusKind.Enabled, null);
        var shell = new Grants(CloudShellPermissions.Shell.Configure);
        var plane = new Grants(CloudShellPermissions.ControlPlane.Configure);
        var both = new Grants(CloudShellPermissions.Shell.Configure, CloudShellPermissions.ControlPlane.Configure);
        Assert.True(catalog.CanChangeActivation(layout, shell));
        Assert.False(catalog.CanChangeActivation(layout, plane));
        Assert.False(catalog.CanChangeActivation(shared, shell));
        Assert.False(catalog.CanChangeActivation(shared, plane));
        Assert.True(catalog.CanChangeActivation(shared, both));
    }

    private sealed class Grants(params string[] permissions) : ICloudShellAuthorizationService
    {
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) => permissions.Contains(permission);
        public bool CanAccessResourceGroup(string? group, string permission) => false;
        public bool CanAccessResource(string resource, string? group, string permission) => false;
    }

    private sealed class CapabilityExtension(string id, string[] provides, string[] consumes, bool resource = false)
        : ICloudShellExtension
    {
        public CloudShellExtensionManifest Manifest { get; } = new(id, id, id, "1.0", provides, consumes);
        public void Configure(ICloudShellExtensionBuilder builder)
        {
            if (resource) builder.AddResourceType<TestComponent>("test.app", "App", "App", "app", 10);
        }
    }

    [Fact]
    public void AddResourceTab_RejectsDuplicatePublicRouteSegment()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            ConfigureExtension(builder => builder
                .AddResourceType<TestComponent>("sample.resource", "Sample", "Sample resource.", "sample", 10)
                .AddResourceTab<TestComponent>(
                    "sample.resource",
                    new ResourceViewId(ResourceTabGroupIds.General, "settings"),
                    "Settings",
                    10)
                .AddResourceTab<TestComponent>(
                    "sample.resource",
                    new ResourceViewId(ResourceTabGroupIds.Management, "SETTINGS"),
                    "Managed settings",
                    20)));

        Assert.Equal(
            "Resource type 'sample.resource' already has resource view 'general:settings' using public route segment 'settings'. Resource view route segments must be unique within a resource type.",
            exception.Message);
    }

    [Fact]
    public void AddResourceTab_RejectsCustomIdUsingPredefinedPublicRouteSegment()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            ConfigureExtension(builder => builder
                .AddResourceType<TestComponent>("sample.resource", "Sample", "Sample resource.", "sample", 10)
                .AddResourceTab<TestComponent>(
                    "sample.resource",
                    new ResourceViewId(ResourceTabGroupIds.Application, "logs"),
                    "Application logs",
                    10)));

        Assert.Equal(
            "Resource type 'sample.resource' cannot contribute resource view 'application:logs' using public route segment 'logs' because that segment is reserved by predefined resource view 'telemetry:logs'. Reuse the predefined view ID to replace that view.",
            exception.Message);
    }

    [Fact]
    public void AddResourceTab_AllowsExactPredefinedViewReplacement()
    {
        var extension = ConfigureExtension(builder => builder
            .AddResourceType<TestComponent>("sample.resource", "Sample", "Sample resource.", "sample", 10)
            .AddResourceTab<TestComponent>(
                "sample.resource",
                ResourcePredefinedViewIds.Logs,
                "Provider logs",
                10));

        var resourceType = Assert.Single(extension.ResourceTypes);
        var tab = Assert.Single(resourceType.ResourceTabs);

        Assert.Equal(ResourcePredefinedViewIds.Logs, tab.Id);
    }

    [Fact]
    public void AddResourceTab_AllowsDistinctPublicRouteSegments()
    {
        var extension = ConfigureExtension(builder => builder
            .AddResourceType<TestComponent>("sample.resource", "Sample", "Sample resource.", "sample", 10)
            .AddResourceTab<TestComponent>(
                "sample.resource",
                new ResourceViewId(ResourceTabGroupIds.General, "settings"),
                "Settings",
                10)
            .AddResourceTab<TestComponent>(
                "sample.resource",
                new ResourceViewId(ResourceTabGroupIds.Management, "diagnostics"),
                "Diagnostics",
                20));

        var resourceType = Assert.Single(extension.ResourceTypes);

        Assert.Equal(2, resourceType.ResourceTabs.Count);
    }

    [Fact]
    public void AddResourceTab_RejectsReservedDashboardAndPreservesOperationalClassification()
    {
        Assert.Throws<InvalidOperationException>(() => ConfigureExtension(builder => builder
            .AddResourceType<TestComponent>("sample.resource", "Sample", "Sample resource.", "sample", 10)
            .AddResourceTab<TestComponent>("sample.resource", new ResourceViewId(ResourceTabGroupIds.General, "dashboard"), "Dashboard", 10)));
        var extension = ConfigureExtension(builder => builder
            .AddResourceType<TestComponent>("sample.resource", "Sample", "Sample resource.", "sample", 10)
            .AddResourceTab<TestComponent>("sample.resource", new ResourceViewId(ResourceTabGroupIds.General, "diagnostics"), "Diagnostics", 10, isOperational: true));
        Assert.True(Assert.Single(Assert.Single(extension.ResourceTypes).ResourceTabs).IsOperational);
    }

    [Fact]
    public void ExplicitResourceSurfacesKeepApplyInConfiguration()
    {
        var extension = ConfigureExtension(builder => builder
            .AddResourceType<TestComponent>("sample.resource", "Sample", "Sample", "sample", 10)
            .AddResourceConfigurationView<TestComponent>("sample.resource",
                new ResourceViewId(ResourceTabGroupIds.General, "settings"), "Settings", 10, showsApplyButton: true, groupTitle: "Provider settings")
            .AddResourceOperationsPane<TestComponent>("sample.resource",
                new ResourceViewId(ResourceTabGroupIds.General, "diagnostics"), "Diagnostics", 20, icon: "metrics"));
        var tabs = Assert.Single(extension.ResourceTypes).ResourceTabs;
        Assert.False(tabs[0].IsOperational);
        Assert.True(tabs[0].ShowsApplyButton);
        Assert.Equal("Provider settings", tabs[0].GroupTitle);
        Assert.True(tabs[1].IsOperational);
        Assert.False(tabs[1].ShowsApplyButton);
        Assert.True(tabs[1].OwnsLayout);
        Assert.False(tabs[0].OwnsLayout);
        Assert.Equal("metrics", tabs[1].Icon);
    }

    [Fact]
    public void OperationsPaneCanRequestShellFraming()
    {
        var extension = ConfigureExtension(builder => builder
            .AddResourceType<TestComponent>("sample.resource", "Sample", "Sample", "sample", 10)
            .AddResourceOperationsPane<TestComponent>("sample.resource",
                new ResourceViewId(ResourceTabGroupIds.General, "diagnostics"), "Diagnostics", 20, ownsLayout: false));
        Assert.False(Assert.Single(Assert.Single(extension.ResourceTypes).ResourceTabs).OwnsLayout);
    }

    private static CloudShellExtensionRegistration ConfigureExtension(
        Action<ICloudShellExtensionBuilder> configure)
    {
        var services = new ServiceCollection();
        services
            .AddCloudShellUi()
            .AddExtension(new TestExtension(configure));

        var registry = Assert.IsType<CloudShellExtensionRegistry>(
            Assert.Single(services, descriptor => descriptor.ServiceType == typeof(CloudShellExtensionRegistry))
                .ImplementationInstance);

        return Assert.Single(registry.Extensions);
    }

    private sealed class TestExtension(Action<ICloudShellExtensionBuilder> configure) : ICloudShellExtension
    {
        public CloudShellExtensionManifest Manifest { get; } = new(
            "sample.extension",
            "Sample extension",
            "Sample extension.",
            "1.0.0",
            [],
            []);

        public void Configure(ICloudShellExtensionBuilder builder) => configure(builder);
    }

    private sealed class TestComponent;
}
