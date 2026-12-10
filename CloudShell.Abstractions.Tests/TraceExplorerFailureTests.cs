using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Shell;
using CloudShell.Hosting.ResourceManager;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Pages.Observability;
using Microsoft.Extensions.Logging.Abstractions;

namespace CloudShell.Abstractions.Tests;

public sealed class TraceExplorerFailureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedQueryIsSafeAndCanBeRetried(bool forbidden)
    {
        var manager = new RecordingTraceManager { Failure = forbidden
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

    [Fact]
    public async Task SourceChangeDiscardsOldFailureAndLoadsNewSelection()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<TraceSpan>>();
        var manager = new RecordingTraceManager { Pending = pending.Task };
        using var explorer = Create(manager);
        var load = Load(explorer);
        typeof(TraceExplorer).GetField("SelectionVersion", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(explorer, 1);
        manager.Pending = null;
        pending.SetException(new HttpRequestException("old source failed"));
        await load;
        Assert.Null(Get(explorer, "LoadError"));
        Assert.Equal(2, manager.Reads);
    }

    [Fact]
    public async Task DisposedExplorerIgnoresPendingFailure()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<TraceSpan>>();
        var manager = new RecordingTraceManager { Pending = pending.Task };
        var explorer = Create(manager);
        var load = Load(explorer);
        explorer.Dispose();
        pending.SetException(new HttpRequestException("late failure"));
        await load;
        Assert.Null(Get(explorer, "LoadError"));
    }

    [Fact]
    public async Task FailedRefreshRetainsTheTraceBeingInspected()
    {
        var span = new TraceSpan("trace", "span", null, "Request", "api", "API", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(20));
        var manager = new RecordingTraceManager { Pending = Task.FromResult<IReadOnlyList<TraceSpan>>([span]) };
        using var explorer = Create(manager);
        await Load(explorer);
        Assert.Equal(true, Get(explorer, "HasLoadedSpans"));
        Assert.Equal("span", Get(explorer, "SelectedSpanId"));
        manager.Pending = null;
        manager.Failure = new HttpRequestException("private provider detail");
        await Load(explorer);
        Assert.Same(span, Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<TraceSpan>>(Get(explorer, "RecentSpans"))));
        Assert.Equal("span", Get(explorer, "SelectedSpanId"));
        Assert.NotNull(Get(explorer, "LoadError"));
    }

    [Fact]
    public async Task InitialParametersDoNotQueryBeforeTheLoadingSurfaceRenders()
    {
        var manager = new RecordingTraceManager();
        using var explorer = Create(manager);
        await (Task)typeof(TraceExplorer).GetMethod("OnParametersSetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(explorer, null)!;
        Assert.Equal(0, manager.Reads);
        Assert.Equal(false, Get(explorer, "HasLoadedSpans"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UndeclaredResourceIsSelectableWhenObservedOrExplicitlyRequested(bool explicitlyRequested)
    {
        using var explorer = Create(new RecordingTraceManager());
        var resource = new Resource("api", "API", "service", "test", "local", null, [], "1", DateTimeOffset.UtcNow, []);
        var unrelated = resource with { Id = "other", Name = "Other" };
        Assert.False(resource.EffectiveObservability.Traces);
        Set(explorer, "ResourcesById", new Dictionary<string, Resource> { [resource.Id] = resource, [unrelated.Id] = unrelated });
        if (explicitlyRequested)
        {
            typeof(TraceExplorer).GetProperty("ResourceId")!.SetValue(explorer, resource.Id);
        }
        else
        {
            Set(explorer, "RecentSpans", new TraceSpan[] { new("trace", "span", null, "Request", resource.Id, "API", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(20)) });
        }
        typeof(TraceExplorer).GetMethod("UpdateTraceResources", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(explorer, null);
        var sources = Assert.IsAssignableFrom<IReadOnlyList<Resource>>(Get(explorer, "TraceResources"));
        Assert.Equal(resource.Id, Assert.Single(sources).Id);
    }

    [Fact]
    public void FilteringKeepsObservedSourcesUntilTheyLeaveTheInventory()
    {
        using var explorer = Create(new RecordingTraceManager());
        var api = new Resource("api", "API", "service", "test", "local", null, [], "1", DateTimeOffset.UtcNow, []);
        var worker = api with { Id = "worker", Name = "Worker" };
        Set(explorer, "ResourcesById", new Dictionary<string, Resource> { [api.Id] = api, [worker.Id] = worker });
        Set(explorer, "RecentSpans", new TraceSpan[] {
            new("trace", "api-span", null, "Request", api.Id, "API", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(20)),
            new("trace", "worker-span", null, "Work", worker.Id, "Worker", "Consumer", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(20)) });
        var update = typeof(TraceExplorer).GetMethod("UpdateTraceResources", BindingFlags.Instance | BindingFlags.NonPublic)!;
        update.Invoke(explorer, null);
        Set(explorer, "RecentSpans", Array.Empty<TraceSpan>());
        update.Invoke(explorer, null);
        Assert.Equal(2, Assert.IsAssignableFrom<IReadOnlyList<Resource>>(Get(explorer, "TraceResources")).Count);

        Set(explorer, "ResourcesById", new Dictionary<string, Resource> { [api.Id] = api });
        update.Invoke(explorer, null);
        Assert.Equal(api.Id, Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<Resource>>(Get(explorer, "TraceResources"))).Id);
    }

    [Fact]
    public async Task ReapplyingQueryAndChangingPresentationKeepInspectedSpan()
    {
        using var explorer = Create(new RecordingTraceManager());
        await ApplyParameters(explorer);
        var spans = new TraceSpan[] { new("trace", "span", null, "Request", "api", "API", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(20)) };
        Set(explorer, "RecentSpans", spans);
        Set(explorer, "SelectedSpanId", "span");
        Set(explorer, "HasLoadedSpans", true);
        Set(explorer, "ResourcesLoaded", true);
        Set(explorer, "LoadError", "Existing retry feedback");
        await ApplyParameters(explorer);
        explorer.ShowResourceDetails = false;
        await ApplyParameters(explorer);
        Assert.Same(spans, Get(explorer, "RecentSpans"));
        Assert.Equal("span", Get(explorer, "SelectedSpanId"));
        Assert.Equal(true, Get(explorer, "HasLoadedSpans"));
        Assert.Equal(true, Get(explorer, "ResourcesLoaded"));
        Assert.Equal("Existing retry feedback", Get(explorer, "LoadError"));
    }

    [Theory]
    [InlineData("ResourceId")]
    [InlineData("ScopeResourceId")]
    [InlineData("TraceId")]
    [InlineData("Inline")]
    public async Task ChangedQueryClearsPreviousSpansAndSelection(string parameter)
    {
        using var explorer = Create(new RecordingTraceManager());
        await ApplyParameters(explorer);
        Set(explorer, "RecentSpans", new TraceSpan[] { new("trace", "span", null, "Request", "api", "API", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(20)) });
        Set(explorer, "SelectedSpanId", "span");
        Set(explorer, "HasLoadedSpans", true);
        Set(explorer, "ResourcesLoaded", true);
        Set(explorer, "LoadError", "Old failure");
        typeof(TraceExplorer).GetProperty(parameter)!.SetValue(explorer, parameter == "Inline" ? true : "other");
        await ApplyParameters(explorer);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<TraceSpan>>(Get(explorer, "RecentSpans")));
        Assert.Null(Get(explorer, "SelectedSpanId"));
        Assert.Equal(false, Get(explorer, "HasLoadedSpans"));
        Assert.Equal(false, Get(explorer, "ResourcesLoaded"));
        Assert.Null(Get(explorer, "LoadError"));
    }

    private static Task ApplyParameters(TraceExplorer explorer) => (Task)typeof(TraceExplorer)
        .GetMethod("OnParametersSetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(explorer, null)!;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LateInventoryDoesNotPublishAfterSelectionChangeOrDisposal(bool dispose)
    {
        using var services = new ServiceCollection().AddOptions().BuildServiceProvider();
        using var explorer = Create(new RecordingTraceManager());
        var pending = new TaskCompletionSource<IReadOnlyList<Resource>>();
        Set(explorer, "DisplaySettings", new ResourceManagerDisplaySettings(
            services.GetRequiredService<IOptionsMonitor<ResourceManagerUiOptions>>(),
            Proxy<ICloudShellAuthorizationService>(() => true),
            Proxy<ICloudShellUserSettingsProvider>(() => Task.FromResult<CloudShellUserSetting?>(null))));
        Set(explorer, "ResourceManager", Proxy<IResourceManager>(() => pending.Task));
        Set(explorer, "ResourcesLoaded", false);
        var original = Get(explorer, "TraceResources");
        var loading = (Task)typeof(TraceExplorer).GetMethod("LoadResourcesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(explorer, [0])!;
        if (dispose) explorer.Dispose();
        else typeof(TraceExplorer).GetField("SelectionVersion", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(explorer, 1);
        pending.SetResult([]);
        await loading;
        Assert.Same(original, Get(explorer, "TraceResources"));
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

    private static TraceExplorer Create(ITraceManager manager)
    {
        var explorer = new TraceExplorer();
        Set(explorer, "TraceManager", manager);
        Set(explorer, "Logger", NullLogger<TraceExplorer>.Instance);
        Set(explorer, "ResourcesLoaded", true);
        return explorer;
    }
    private static Task Load(TraceExplorer explorer) => (Task)typeof(TraceExplorer)
        .GetMethod("LoadSpansAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(explorer, null)!;
    private static void Set(object target, string name, object value) => typeof(TraceExplorer)
        .GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static object? Get(object target, string name) => typeof(TraceExplorer)
        .GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);
    private sealed class RecordingTraceManager : ITraceManager
    {
        public Exception? Failure;
        public Task<IReadOnlyList<TraceSpan>>? Pending;
        public int Reads;
        public Task<IReadOnlyList<TraceSpan>> ListTraceSpansAsync(TraceQuery? query = null, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Pending ?? (Failure is null ? Task.FromResult<IReadOnlyList<TraceSpan>>([]) : Task.FromException<IReadOnlyList<TraceSpan>>(Failure));
        }
        public Task IngestTraceSpansAsync(IEnumerable<TraceSpan> spans, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
