using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers.UI.ContainerApplication.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ApplicationMonitoringLoadingTests
{
    [Fact]
    public async Task PendingLookupShowsLoadingInsteadOfUnavailable()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async (renderer, _) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedMonitoring>(Parameters());
            Assert.Contains("Loading monitoring", rendered.ToHtmlString());
            Assert.DoesNotContain("Monitoring is unavailable", rendered.ToHtmlString());
            pending.SetResult(null);
            await rendered.QuiescenceTask;
            Assert.Contains("Monitoring is unavailable", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task FailedLookupOffersRetryWithoutPrivateDiagnostics()
    {
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedMonitoring>(Parameters());
            Assert.Contains("Unable to load monitoring", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
        }, () => Task.FromException<Resource?>(new Exception("private diagnostics")));
    }

    [Fact]
    public async Task RefreshRetainsReadingsUntilSuccessAndAfterFailure()
    {
        var snapshot = new ResourceMonitoringSnapshot("app", "Test", DateTimeOffset.UtcNow, []);
        var monitoring = new MonitoringManager { Read = () => Task.FromResult<ResourceMonitoringSnapshot?>(snapshot) };
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedMonitoring>(Parameters());
            Assert.Same(snapshot, Property(capture.Component!, "ApplicationSnapshot"));
            var pending = new TaskCompletionSource<ResourceMonitoringSnapshot?>();
            monitoring.Read = () => pending.Task;
            var refresh = capture.Component!.Refresh();
            Assert.Contains("Refreshing Monitoring", rendered.ToHtmlString());
            Assert.Same(snapshot, Property(capture.Component, "ApplicationSnapshot"));
            pending.SetException(new Exception("private diagnostics"));
            await refresh;
            Assert.Same(snapshot, Property(capture.Component, "ApplicationSnapshot"));
            Assert.Contains("Showing the last available readings", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(new("app", "App", "Container app", "test", "local", ResourceState.Running,
            [], "1", DateTimeOffset.UtcNow, [], TypeId: "application.container-app")), monitoring);
    }

    [Fact]
    public async Task LateResponseCannotReplaceNewResourceSelection()
    {
        var pending = new TaskCompletionSource<Resource?>();
        var reads = 0;
        await Render(async (renderer, capture) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedMonitoring>(Parameters());
            capture.Component!.ResourceId = "other";
            await capture.Component.Refresh();
            pending.SetResult(new("app", "Old app", "Container app", "test", "local", ResourceState.Running,
                [], "1", DateTimeOffset.UtcNow, [], TypeId: "application.container-app"));
            await rendered.QuiescenceTask;
            Assert.Null(Property(capture.Component, "Application"));
            Assert.Contains("Monitoring is unavailable", rendered.ToHtmlString());
        }, () => ++reads == 1 ? pending.Task : Task.FromResult<Resource?>(null));
    }

    [Fact]
    public async Task PausedPanelSkipsParentUpdatesButAllowsRefreshAndSelectionChanges()
    {
        var reads = 0;
        await Render(async (renderer, capture) =>
        {
            await renderer.RenderComponentAsync<CapturedMonitoring>(Parameters());
            var component = capture.Component!;
            component.Pause();
            await component.SetParametersAsync(Parameters());
            Assert.Equal(1, reads);
            await component.Refresh();
            Assert.Equal(2, reads);
            await component.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "other" }));
            Assert.Equal(3, reads);
        }, () => { reads++; return Task.FromResult<Resource?>(null); });
    }

    [Fact]
    public async Task ReplicaFailureAndIncompatibleUnitsDoNotCorruptAvailableReadings()
    {
        var now = DateTimeOffset.UtcNow;
        Resource Replica(string id) => new(id, id, "Replica", "test", "local", ResourceState.Running,
            [], "1", now, [], TypeId: "runtime.container",
            Attributes: new Dictionary<string, string> { [ResourceAttributeNames.RuntimeKind] = "containerReplica" },
            Capabilities: [new(ResourceCapabilityIds.Monitoring)]);
        var monitoring = new MonitoringManager
        {
            ReadReplica = id => id == "broken"
                ? throw new Exception("private diagnostics")
                : new(id, "Test", now, [
                    new("resource.cpu.usage", 12.5, "%", now),
                    new("resource.memory.usage", 512, id == "other" ? "pages" : "bytes", now)
                ])
        };
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedMonitoring>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Read failed", html);
            Assert.DoesNotContain("private diagnostics", html);
            Assert.Contains("2 of 3 replicas observed", html);
            Assert.Contains("25%", html);
            Assert.Contains("1 of 3 replicas", html);
            Assert.Contains("512 B", html);
            Assert.DoesNotContain("1 KB", html);
        }, () => Task.FromResult<Resource?>(new("app", "App", "Container app", "test", "local", ResourceState.Running,
            [], "1", now, [], TypeId: "application.container-app",
            Attributes: new Dictionary<string, string> { [ResourceAttributeNames.ContainerReplicasEnabled] = "true" })),
            monitoring, [Replica("broken"), Replica("good"), Replica("other")]);
    }

    [Fact]
    public async Task PagedReplicaMonitoringSummarizesAllReadingsIncludingLaterPages()
    {
        var now = DateTimeOffset.UtcNow;
        var children = Enumerable.Range(1, 7).Select(i => new Resource($"child-{i}", $"Worker {i}", "Replica",
            "test", "local", ResourceState.Running, [], "1", now, [], TypeId: "runtime.container",
            Attributes: new Dictionary<string, string> { [ResourceAttributeNames.RuntimeKind] = "containerReplica" },
            Capabilities: [new(ResourceCapabilityIds.Monitoring)])).ToArray();
        var monitoring = new MonitoringManager
        {
            ReadReplica = id => id == "child-7" ? null : new(id, "Test", now, [new("resource.cpu.usage", 5, "%", now)])
        };

        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedMonitoring>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("6 of 7 replicas observed", html);
            Assert.Contains("30%", html);
            Assert.Contains("Search replicas", html);
            Assert.Contains("Monitoring status", html);
            Assert.Contains("Unavailable", html);
            Assert.Contains("Worker 5", html);
            Assert.DoesNotContain("Worker 6", html);
        }, () => Task.FromResult<Resource?>(new("app", "App", "Container app", "test", "local", ResourceState.Running,
            [], "1", now, [], TypeId: "application.container-app",
            Attributes: new Dictionary<string, string> { [ResourceAttributeNames.ContainerReplicasEnabled] = "true" })),
            monitoring, children);
    }

    private static object? Property(object component, string name) => typeof(ApplicationMonitoring)
        .GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static ParameterView Parameters() => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "app" });

    private static async Task Render(Func<HtmlRenderer, Capture, Task> test, Func<Task<Resource?>> lookup, MonitoringManager? monitoring = null, IReadOnlyList<Resource>? children = null)
    {
        var resources = DispatchProxy.Create<IResourceManager, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)resources).Handler = (method, _) =>
            method.Name == nameof(IResourceManager.ListResourceChildrenAsync) ? Task.FromResult(children!) : lookup();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(resources);
        services.AddSingleton<IResourceMonitoringManager>(monitoring ?? new());
        var capture = new Capture();
        services.AddSingleton(capture);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer, capture));
    }

    public sealed class Capture { public CapturedMonitoring? Component; }
    public sealed class CapturedMonitoring : ApplicationMonitoring
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public void Pause() => typeof(ApplicationMonitoring).GetProperty("AutoRefresh", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(this, false);
        public Task Refresh() => (Task)typeof(ApplicationMonitoring).GetMethod("RefreshAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null)!;
    }
    private sealed class MonitoringManager : IResourceMonitoringManager
    {
        public Func<string, ResourceMonitoringSnapshot?>? ReadReplica;
        public Func<Task<ResourceMonitoringSnapshot?>> Read = () => Task.FromResult<ResourceMonitoringSnapshot?>(null);
        public Task<bool> HasResourceMonitoringAsync(string resourceId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<ResourceMonitoringSnapshot?> GetResourceMonitoringAsync(string resourceId, CancellationToken cancellationToken = default) => ReadReplica is null ? Read() : Task.FromResult(ReadReplica(resourceId));
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
