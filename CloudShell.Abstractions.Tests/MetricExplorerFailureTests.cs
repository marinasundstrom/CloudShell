using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Shell;
using CloudShell.Hosting.ResourceManager;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Pages.Observability;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using CloudShell.Hosting.Observability;

namespace CloudShell.Abstractions.Tests;

public sealed class MetricExplorerFailureTests
{
    [Theory]
    [InlineData("graphs")]
    [InlineData("stream")]
    public void SwitchingMetricViewsPreservesWorkspaceAndScope(string view)
    {
        using var explorer = Create(new RecordingMetricManager());
        string Route() => (string)typeof(MetricExplorer)
            .GetMethod("BuildMetricRoute", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(explorer, ["sample:api", "replica:1", view])!;

        Assert.Equal($"/telemetry/metrics?scopeResourceId=replica%3A1&view={view}&resourceId=sample%3Aapi", Route());
        explorer.Workspace = new([], null, "sample:api", false, null, null, resource => resource.Name);
        Assert.Equal($"/resources/sample%3Aapi/metrics?scopeResourceId=replica%3A1&view={view}", Route());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedQueryIsSafeAndCanBeRetried(bool forbidden)
    {
        var manager = new RecordingMetricManager { Failure = forbidden
            ? new UnauthorizedAccessException("private provider detail")
            : new HttpRequestException("private provider detail") };
        using var explorer = Create(manager);
        await Load(explorer);
        var error = Assert.IsType<string>(Get(explorer, "LoadError"));
        Assert.DoesNotContain("private provider detail", error);
        Assert.Contains(forbidden ? "permissions" : "Control Plane", error);
        manager.Failure = null;
        await Load(explorer);
        Assert.Null(Get(explorer, "LoadError"));
        Assert.Equal(2, manager.Reads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceChangeDiscardsOldResponseAndLoadsNewSelection(bool failed)
    {
        var pending = new TaskCompletionSource<IReadOnlyList<MetricPoint>>();
        var manager = new RecordingMetricManager { Pending = pending.Task };
        using var explorer = Create(manager);
        await ApplyParameters(explorer);
        Set(explorer, "ResourcesLoaded", true);
        var load = Load(explorer);
        var oldToken = manager.LastToken;
        explorer.ResourceId = "worker";
        await ApplyParameters(explorer);
        Assert.True(oldToken.IsCancellationRequested);

        var api = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<Resource>>(Get(explorer, "MetricResources")));
        Set(explorer, "MetricResources", new[] { api with { Id = "worker", Name = "Worker" } });
        Set(explorer, "ResourcesLoaded", true);
        var next = new TaskCompletionSource<IReadOnlyList<MetricPoint>>();
        manager.Pending = next.Task;
        var current = Load(explorer);
        Assert.Equal("worker", manager.LastQuery?.ResourceId);
        Assert.False(manager.LastToken.IsCancellationRequested);
        if (failed) pending.SetException(new HttpRequestException("old source failed"));
        else pending.SetResult([new("old metric", "old", "Old", 99, DateTimeOffset.UtcNow)]);
        await load;
        Assert.Equal(true, Get(explorer, "IsRefreshingPoints"));
        Assert.Null(Get(explorer, "LoadError"));
        await Load(explorer);
        Assert.Equal(2, manager.Reads);
        next.SetResult([new("requests", "worker", "Worker", 20, DateTimeOffset.UtcNow)]);
        await current;
        Assert.Equal(false, Get(explorer, "IsRefreshingPoints"));
        Assert.Equal("requests", Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<MetricPoint>>(Get(explorer, "RecentPoints"))).Name);
    }

    [Fact]
    public async Task DisposedExplorerIgnoresPendingFailure()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<MetricPoint>>();
        var manager = new RecordingMetricManager { Pending = pending.Task };
        var explorer = Create(manager);
        var load = Load(explorer);
        explorer.Dispose();
        Assert.True(manager.LastToken.IsCancellationRequested);
        pending.SetException(new HttpRequestException("late failure"));
        await load;
        Assert.Null(Get(explorer, "LoadError"));
    }

    [Fact]
    public async Task FailedRefreshRetainsTheMetricResults()
    {
        var point = new MetricPoint("requests", "api", "API", 20, DateTimeOffset.UtcNow);
        var manager = new RecordingMetricManager { Pending = Task.FromResult<IReadOnlyList<MetricPoint>>([point]) };
        using var explorer = Create(manager);
        await Load(explorer);
        Assert.Equal(true, Get(explorer, "HasLoadedPoints"));
        manager.Pending = null;
        manager.Failure = new HttpRequestException("private provider detail");
        await Load(explorer);
        Assert.Same(point, Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<MetricPoint>>(Get(explorer, "RecentPoints"))));
        Assert.NotNull(Get(explorer, "LoadError"));
    }

    [Fact]
    public async Task InitialParametersDoNotQueryBeforeTheLoadingSurfaceRenders()
    {
        var manager = new RecordingMetricManager();
        using var explorer = Create(manager);
        await (Task)typeof(MetricExplorer).GetMethod("OnParametersSetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(explorer, null)!;
        Assert.Equal(0, manager.Reads);
        Assert.Equal(false, Get(explorer, "HasLoadedPoints"));
    }

    [Fact]
    public async Task ReapplyingSelectionAndChangingDisplayModePreserveResults()
    {
        using var explorer = Create(new RecordingMetricManager());
        await ApplyParameters(explorer);
        var points = new MetricPoint[] { new("requests", "api", "API", 20, DateTimeOffset.UtcNow) };
        Set(explorer, "RecentPoints", points);
        Set(explorer, "HasLoadedPoints", true);
        Set(explorer, "ResourcesLoaded", true);
        Set(explorer, "LoadError", "Existing retry feedback");
        await ApplyParameters(explorer);
        explorer.View = "graphs";
        await ApplyParameters(explorer);
        Assert.Same(points, Get(explorer, "RecentPoints"));
        Assert.Equal(true, Get(explorer, "HasLoadedPoints"));
        Assert.Equal(true, Get(explorer, "ResourcesLoaded"));
        Assert.Equal("Existing retry feedback", Get(explorer, "LoadError"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangingResourceOrScopeClearsPreviousResults(bool resource)
    {
        using var explorer = Create(new RecordingMetricManager());
        await ApplyParameters(explorer);
        Set(explorer, "RecentPoints", new MetricPoint[] { new("requests", "api", "API", 20, DateTimeOffset.UtcNow) });
        Set(explorer, "HasLoadedPoints", true);
        Set(explorer, "ResourcesLoaded", true);
        Set(explorer, "LoadError", "Old failure");
        if (resource) explorer.ResourceId = "other";
        else explorer.ScopeResourceId = "other-scope";
        await ApplyParameters(explorer);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<MetricPoint>>(Get(explorer, "RecentPoints")));
        Assert.Equal(false, Get(explorer, "HasLoadedPoints"));
        Assert.Equal(false, Get(explorer, "ResourcesLoaded"));
        Assert.Null(Get(explorer, "LoadError"));
    }

    private static Task ApplyParameters(MetricExplorer explorer) => (Task)typeof(MetricExplorer)
        .GetMethod("OnParametersSetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(explorer, null)!;

    [Fact]
    public async Task DiscoveryCombinesDeclaredAndObservedVisibleSourcesAndKeepsSelection()
    {
        using var services = new ServiceCollection().AddOptions().BuildServiceProvider();
        var manager = new RecordingMetricManager();
        using var explorer = Create(manager);
        var api = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<Resource>>(Get(explorer, "MetricResources")));
        var worker = api with { Id = "worker", Name = "Worker", Observability = new ResourceObservability(Metrics: true) };
        var other = api with { Id = "other", Name = "Another" };
        Set(explorer, "DisplaySettings", new ResourceManagerDisplaySettings(
            services.GetRequiredService<IOptionsMonitor<ResourceManagerUiOptions>>(),
            Proxy<ICloudShellAuthorizationService>(() => true),
            Proxy<ICloudShellUserSettingsProvider>(() => Task.FromResult<CloudShellUserSetting?>(null))));
        Set(explorer, "ResourceManager", Proxy<IResourceManager>(() =>
            Task.FromResult<IReadOnlyList<Resource>>([worker, api, other])));
        Set(explorer, "ResourcesLoaded", false);
        manager.Pending = Task.FromResult<IReadOnlyList<MetricPoint>>([
            new("requests", "API", "API", 1, DateTimeOffset.UtcNow),
            new("requests", "hidden", "Hidden", 1, DateTimeOffset.UtcNow)]);
        await Load(explorer);
        Assert.Equal([api, worker], Assert.IsAssignableFrom<IReadOnlyList<Resource>>(Get(explorer, "MetricResources")));
        manager.Pending = Task.FromResult<IReadOnlyList<MetricPoint>>([
            new("requests", "other", "Other", 2, DateTimeOffset.UtcNow)]);
        Set(explorer, "ResourcesLoaded", false);
        await Load(explorer);
        Assert.Equal([other, api, worker], Assert.IsAssignableFrom<IReadOnlyList<Resource>>(Get(explorer, "MetricResources")));
        Assert.Equal("api", manager.LastQuery?.ResourceId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateInventoryDoesNotPublishAfterSelectionChangeOrDisposal(bool dispose)
    {
        using var services = new ServiceCollection().AddOptions().BuildServiceProvider();
        using var explorer = Create(new RecordingMetricManager());
        var pending = new TaskCompletionSource<IReadOnlyList<Resource>>();
        Set(explorer, "DisplaySettings", new ResourceManagerDisplaySettings(
            services.GetRequiredService<IOptionsMonitor<ResourceManagerUiOptions>>(),
            Proxy<ICloudShellAuthorizationService>(() => true),
            Proxy<ICloudShellUserSettingsProvider>(() => Task.FromResult<CloudShellUserSetting?>(null))));
        Set(explorer, "ResourceManager", Proxy<IResourceManager>(() => pending.Task));
        Set(explorer, "ResourcesLoaded", false);
        var original = Get(explorer, "MetricResources");
        await ApplyParameters(explorer);
        var loading = Load(explorer);
        if (dispose) explorer.Dispose();
        else
        {
            explorer.ResourceId = "worker";
            await ApplyParameters(explorer);
        }
        pending.SetResult([]);
        await loading;
        Assert.Same(original, Get(explorer, "MetricResources"));
        Assert.Equal(false, Get(explorer, "ResourcesLoaded"));
    }

    private static T Proxy<T>(Func<object?> action) where T : class
    {
        var proxy = DispatchProxy.Create<T, CallbackProxy>();
        ((CallbackProxy)(object)proxy).Action = action;
        return proxy;
    }

    public class CallbackProxy : DispatchProxy
    {
        public Func<object?> Action = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Action();
    }

    private static MetricExplorer Create(IMetricManager manager)
    {
        var explorer = new MetricExplorer();
        Set(explorer, "MetricManager", manager);
        Set(explorer, "Logger", NullLogger<MetricExplorer>.Instance);
        Set(explorer, "ResourcesLoaded", true);
        Set(explorer, "MetricVisualizations", new TestOptions());
        Set(explorer, "MetricResources", new Resource[] { new("api", "API", "service", "test", "local", null, [], "1", DateTimeOffset.UtcNow, []) });
        return explorer;
    }
    private static Task Load(MetricExplorer explorer) => (Task)typeof(MetricExplorer)
        .GetMethod("LoadPointsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(explorer, null)!;
    private static void Set(object target, string name, object value) => typeof(MetricExplorer)
        .GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static object? Get(object target, string name) => typeof(MetricExplorer)
        .GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);
    private sealed class TestOptions : IOptionsMonitor<MetricVisualizationOptions>
    {
        public MetricVisualizationOptions CurrentValue { get; } = new();
        public MetricVisualizationOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<MetricVisualizationOptions, string?> listener) => null;
    }
    private sealed class RecordingMetricManager : IMetricManager
    {
        public Exception? Failure;
        public Task<IReadOnlyList<MetricPoint>>? Pending;
        public int Reads;
        public CancellationToken LastToken;
        public MetricQuery? LastQuery;
        public Task<IReadOnlyList<MetricPoint>> ListMetricPointsAsync(MetricQuery? query = null, CancellationToken cancellationToken = default)
        {
            LastToken = cancellationToken;
            LastQuery = query;
            Reads++;
            return Pending ?? (Failure is null ? Task.FromResult<IReadOnlyList<MetricPoint>>([new("requests", "api", "API", 20, DateTimeOffset.UtcNow)]) : Task.FromException<IReadOnlyList<MetricPoint>>(Failure));
        }
        public Task IngestMetricPointsAsync(IEnumerable<MetricPoint> points, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
