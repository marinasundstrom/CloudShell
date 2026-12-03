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
        var load = Load(explorer);
        typeof(MetricExplorer).GetField("SelectionVersion", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(explorer, 1);
        manager.Pending = null;
        if (failed) pending.SetException(new HttpRequestException("old source failed"));
        else pending.SetResult([new("old metric", "old", "Old", 99, DateTimeOffset.UtcNow)]);
        await load;
        Assert.Null(Get(explorer, "LoadError"));
        Assert.Equal(2, manager.Reads);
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
        public Task<IReadOnlyList<MetricPoint>> ListMetricPointsAsync(MetricQuery? query = null, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Pending ?? (Failure is null ? Task.FromResult<IReadOnlyList<MetricPoint>>([new("requests", "api", "API", 20, DateTimeOffset.UtcNow)]) : Task.FromException<IReadOnlyList<MetricPoint>>(Failure));
        }
        public Task IngestMetricPointsAsync(IEnumerable<MetricPoint> points, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
