using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Shell;
using CloudShell.Hosting.ResourceManager;
using CloudShell.Hosting.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Pages.Observability;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Components;

namespace CloudShell.Abstractions.Tests;

public sealed class TraceExplorerFailureTests
{
    [Theory]
    [InlineData("  RESERVE  ")]
    [InlineData("worker")]
    [InlineData("child-id")]
    public void SearchSelectsChildAndKeepsWholeTraceStatistics(string term)
    {
        var entry = new TraceSpan("trace-id", "root", null, "POST", "api", "API", "Server", "Error",
            DateTimeOffset.UtcNow, TimeSpan.FromSeconds(1));
        var child = entry with { Name = "Reserve", SpanId = "child-id", ParentSpanId = "root",
            ServiceName = "Worker", Status = "Ok", Duration = TimeSpan.FromMilliseconds(10) };
        TraceSpan[] spans = [entry, child, entry with { TraceId = "unrelated" }];
        var trace = Assert.Single(RecentTraceSummary.FromSpans(spans, term));
        Assert.Equal(child, trace.Match);
        Assert.Equal(entry.Duration, trace.Duration);
        Assert.Equal(2, trace.SpanCount);
        Assert.Equal("root", trace.ErrorSpanId);
        Assert.Null(Assert.Single(RecentTraceSummary.FromSpans(spans, "trace-ID")).Match);
        Assert.Empty(RecentTraceSummary.FromSpans(spans, "missing"));
    }

    [Fact]
    public async Task LinkedSpanIsSelectedOnceAndMissingLinksFallBackToRoot()
    {
        var root = new TraceSpan("trace", "root", null, "Request", "api", "API", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.Zero);
        var child = root with { SpanId = "child", ParentSpanId = "root", Status = "Error" };
        using var explorer = Create(new RecordingTraceManager
        {
            Pending = Task.FromResult<IReadOnlyList<TraceSpan>>([root, child])
        });
        void LinkTo(string id) => ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(TraceExplorer.TraceId)] = "trace",
            [nameof(TraceExplorer.SpanId)] = id
        }).SetParameterProperties(explorer);

        LinkTo("child");
        await ApplyParameters(explorer);
        Set(explorer, "ResourcesLoaded", true);
        await Load(explorer);
        Assert.Equal("child", Get(explorer, "SelectedSpanId"));

        Set(explorer, "SelectedSpanId", "root");
        await ApplyParameters(explorer);
        await Load(explorer);
        Assert.Equal("root", Get(explorer, "SelectedSpanId"));

        LinkTo("missing");
        await ApplyParameters(explorer);
        Set(explorer, "ResourcesLoaded", true);
        await Load(explorer);
        Assert.Equal("root", Get(explorer, "SelectedSpanId"));
    }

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TraceChangeStartsImmediatelyAndIgnoresLateResponse(bool failed)
    {
        var pending = new TaskCompletionSource<IReadOnlyList<TraceSpan>>();
        var manager = new RecordingTraceManager { Pending = pending.Task };
        using var explorer = Create(manager);
        await ApplyParameters(explorer);
        Set(explorer, "ResourcesLoaded", true);
        var load = Load(explorer);
        var token = manager.LastToken;
        explorer.TraceId = "new";
        await ApplyParameters(explorer);
        Assert.True(token.IsCancellationRequested);

        Set(explorer, "ResourcesLoaded", true);
        var next = new TaskCompletionSource<IReadOnlyList<TraceSpan>>();
        manager.Pending = next.Task;
        var current = Load(explorer);
        Assert.Equal("new", manager.LastQuery?.TraceId);
        Assert.False(manager.LastToken.IsCancellationRequested);
        if (failed) pending.SetException(new HttpRequestException("old source failed"));
        else pending.SetResult([new("old", "old-span", null, "Old", "api", "API", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.Zero)]);
        await load;
        Assert.Null(Get(explorer, "LoadError"));
        Assert.Null(Get(explorer, "SelectedSpanId"));
        Assert.Equal(true, Get(explorer, "IsRefreshingSpans"));
        await Load(explorer);
        Assert.Equal(2, manager.Reads);
        next.SetResult([new("new", "new-span", null, "Request", "api", "API", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.Zero)]);
        await current;
        Assert.Equal("new-span", Get(explorer, "SelectedSpanId"));
        Assert.Equal(false, Get(explorer, "IsRefreshingSpans"));
    }

    [Fact]
    public async Task RepeatedSpanIdsAreDeduplicatedOnlyWithinTheirTrace()
    {
        var span = new TraceSpan("first", "id", null, "Operation", "api", "API", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(1));
        var manager = new RecordingTraceManager
        {
            Pending = Task.FromResult<IReadOnlyList<TraceSpan>>([span, span with { SpanId = "ID" }, span with { TraceId = "second" }])
        };
        using var explorer = Create(manager);
        await Load(explorer);
        var spans = Assert.IsAssignableFrom<IReadOnlyList<TraceSpan>>(Get(explorer, "RecentSpans"));
        Assert.Equal(["first", "second"], spans.Select(item => item.TraceId));
    }

    [Fact]
    public void WaterfallHandlesCyclicParentsAndScalesShortSpansToTheTraceDuration()
    {
        var api = new TraceSpan("trace", "a", "b", "Operation", "api", "API", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromTicks(4000));
        var child = api with { SpanId = "b", ParentSpanId = "a", Duration = TimeSpan.FromTicks(2000), Status = "Error" };
        var build = typeof(TraceExplorer).GetMethod("BuildTraceView", BindingFlags.Static | BindingFlags.NonPublic)!;
        var view = build.Invoke(null, [new[] { api, child }])!;
        var rows = Assert.IsAssignableFrom<Array>(view.GetType().GetProperty("Rows")!.GetValue(view));
        Assert.Equal(2, rows.Length);
        var parent = rows.GetValue(1)!;
        Assert.Equal(true, parent.GetType().GetProperty("NeedsAttention")!.GetValue(parent));
        Assert.Equal(100d, parent.GetType().GetProperty("WidthPercent")!.GetValue(parent));
        var services = Assert.IsAssignableFrom<Array>(view.GetType().GetProperty("Services")!.GetValue(view));
        var service = services.GetValue(0)!;
        Assert.Equal(100d, service.GetType().GetProperty("Percent")!.GetValue(service));
    }

    [Fact]
    public async Task ReturningToResultsFindsTheOriginalTraceAfterNewArrivals()
    {
        var now = DateTimeOffset.UtcNow;
        var spans = Enumerable.Range(0, 20).Select(i => new TraceSpan(
            $"trace-{i}", $"span-{i}", null, "Request", "api", "API", "Server", i % 2 == 0 ? "Error" : "Ok",
            now.AddSeconds(-i), TimeSpan.FromMilliseconds(1))).ToArray();
        using var explorer = Create(new RecordingTraceManager { Pending = Task.FromResult<IReadOnlyList<TraceSpan>>(spans) });
        await ApplyParameters(explorer);
        Set(explorer, "TraceSearch", "request");
        Set(explorer, "ErrorsOnly", true);
        explorer.TraceId = "trace-18";
        await ApplyParameters(explorer);
        explorer.TraceId = null;
        await ApplyParameters(explorer);
        Set(explorer, "ResourcesLoaded", true);
        await Load(explorer);
        var start = typeof(TraceExplorer).GetField("TraceStart", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Assert.Equal(8, start.GetValue(explorer));
        Assert.Equal("request", Get(explorer, "TraceSearch"));
        Assert.Equal(true, Get(explorer, "ErrorsOnly"));
        explorer.ScopeResourceId = "new-scope";
        await ApplyParameters(explorer);
        Assert.Equal(0, start.GetValue(explorer));
        Assert.Null(Get(explorer, "TraceSearch"));
        Assert.Equal(false, Get(explorer, "ErrorsOnly"));
    }

    [Fact]
    public async Task RecentTracePagesKeepEveryTraceAndClampWhenTheWindowShrinks()
    {
        var spans = Enumerable.Range(1, 21).Select(i => new TraceSpan(
            $"trace-{i}", $"span-{i}", null, "Request", "api", "API", "Server", "Ok",
            DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(i))).ToArray();
        var manager = new RecordingTraceManager { Pending = Task.FromResult<IReadOnlyList<TraceSpan>>(spans) };
        using var explorer = Create(manager);
        await Load(explorer);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(TraceExplorer);
        var summaries = type.GetMethod("BuildRecentTraceSummaries", flags)!.Invoke(explorer, [spans]);
        Assert.Equal(21, Assert.IsAssignableFrom<Array>(summaries).Length);
        var move = type.GetMethod("MoveTracePage", flags)!;
        var start = type.GetField("TraceStart", flags)!;
        move.Invoke(explorer, [1, 21]);
        move.Invoke(explorer, [1, 21]);
        Assert.Equal(16, start.GetValue(explorer));
        await Load(explorer);
        Assert.Equal(16, start.GetValue(explorer));
        manager.Pending = Task.FromResult<IReadOnlyList<TraceSpan>>(spans[..10]);
        await Load(explorer);
        Assert.Equal(8, start.GetValue(explorer));
        type.GetMethod("SelectTraceSortMode", flags)!.Invoke(explorer,
            [new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "newest" }]);
        Assert.Equal(0, start.GetValue(explorer));
    }

    [Fact]
    public async Task DisposedExplorerIgnoresPendingFailure()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<TraceSpan>>();
        var manager = new RecordingTraceManager { Pending = pending.Task };
        var explorer = Create(manager);
        var load = Load(explorer);
        explorer.Dispose();
        Assert.True(manager.LastToken.IsCancellationRequested);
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
        public CancellationToken LastToken;
        public TraceQuery? LastQuery;
        public Task<IReadOnlyList<TraceSpan>> ListTraceSpansAsync(TraceQuery? query = null, CancellationToken cancellationToken = default)
        {
            LastToken = cancellationToken;
            LastQuery = query;
            Reads++;
            return Pending ?? (Failure is null ? Task.FromResult<IReadOnlyList<TraceSpan>>([]) : Task.FromException<IReadOnlyList<TraceSpan>>(Failure));
        }
        public Task IngestTraceSpansAsync(IEnumerable<TraceSpan> spans, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
