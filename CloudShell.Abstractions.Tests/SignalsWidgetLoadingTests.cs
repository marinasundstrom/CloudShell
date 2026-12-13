using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Operations;
using CloudShell.Hosting.ResourceManager;
using CloudShell.Hosting.Observability;

namespace CloudShell.Abstractions.Tests;

public sealed class SignalsWidgetLoadingTests
{
    [Fact]
    public async Task SlowReadFinishesAcrossRepeatedDashboardRefreshes()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<TraceSpan>>();
        var calls = 0;
        using var widget = Create(() => { calls++; return pending.Task; });
        var initial = Load(widget);
        widget.Context = widget.Context with { UpdatedAt = DateTimeOffset.UtcNow };
        await Load(widget);
        await Load(widget);
        Assert.Equal(1, calls);
        pending.SetResult([new("trace", "span", null, "Slow request", "test", "Test", "Server", "Ok",
            DateTimeOffset.UtcNow, TimeSpan.FromSeconds(7))]);
        await initial;
        Assert.Equal("Slow request", SingleEntryProperty(widget, "Text"));
        await Load(widget);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task LosingPermissionClearsSnapshotAndRejectsLateTraceData()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<TraceSpan>>();
        TraceSpan[] spans = [new("trace", "span", null, "Private", "test", "Test", "Server", "Ok",
            DateTimeOffset.UtcNow, TimeSpan.Zero)];
        var calls = 0;
        using var widget = Create(() => ++calls == 1 ? Task.FromResult<IReadOnlyList<TraceSpan>>(spans) : pending.Task);
        await Load(widget);
        Assert.Single(Get<System.Collections.IList>(widget, "Items"));
        var refresh = Load(widget);
        var auth = (ResourceHealthLoadingTests.ManagerProxy)typeof(SignalsWidget).GetProperty("Authorization", Flags)!.GetValue(widget)!;
        auth.Handler = (_, _) => false;
        await Load(widget);
        pending.SetResult(spans);
        await refresh;
        Assert.Empty(Get<System.Collections.IList>(widget, "Items"));
        Assert.Equal("Access denied", Get<string>(widget, "Message"));
        Assert.False(Get<bool>(widget, "HasLoaded"));
    }

    [Fact]
    public async Task FailedWidgetCanRetryIndependently()
    {
        var fail = true;
        using var widget = Create(() => fail
            ? Task.FromException<IReadOnlyList<TraceSpan>>(new Exception("private details"))
            : Task.FromResult<IReadOnlyList<TraceSpan>>([]));
        await Load(widget);
        Assert.True(Get<bool>(widget, "Failed"));
        Assert.False(Get<bool>(widget, "HasLoaded"));
        Assert.DoesNotContain("private details", Get<string>(widget, "Message"));
        fail = false;
        await Load(widget);
        Assert.False(Get<bool>(widget, "Failed"));
        Assert.True(Get<bool>(widget, "HasLoaded"));
    }

    [Fact]
    public async Task RefreshRetainsSnapshotAndScopeSwitchClearsIt()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<TraceSpan>>();
        var calls = 0;
        using var widget = Create(() => ++calls == 1 ? Task.FromResult<IReadOnlyList<TraceSpan>>([new("trace", "span", null, "Request", "test", "Test", "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(20))]) : pending.Task);
        await Load(widget);
        var items = Get<System.Collections.IList>(widget, "Items");
        Assert.Single(items);
        var refresh = Load(widget);
        Assert.True(Get<CloudShell.Components.PanelRefresh>(widget, "Refresh").IsLoading);
        Assert.True(Get<bool>(widget, "HasLoaded"));
        Assert.Same(items, Get<object>(widget, "Items"));
        widget.Context = new([], null, "other", false, null, null, r => r.Name);
        var changed = Load(widget);
        Assert.False(Get<bool>(widget, "HasLoaded"));
        pending.SetResult([]);
        await Task.WhenAll(refresh, changed);
        Assert.True(Get<bool>(widget, "HasLoaded"));
    }

    [Fact]
    public async Task PagingSurvivesRefreshClampsToShorterSnapshotsAndResetsOnScopeChange()
    {
        var count = 8;
        var now = DateTimeOffset.UtcNow;
        using var widget = Create(() => Task.FromResult<IReadOnlyList<TraceSpan>>(
            Enumerable.Range(1, count).Select(i => new TraceSpan($"trace-{i}", $"span-{i}", null,
                $"Request {i}", "test", "Test", "Server", "Ok", now.AddSeconds(-i), TimeSpan.FromMilliseconds(i))).ToArray()));
        void Move(int direction) => typeof(SignalsWidget).GetMethod("Move", Flags)!.Invoke(widget, [direction]);

        await Load(widget);
        Move(1);
        Move(1);
        Move(1);
        Assert.Equal(6, Get<int>(widget, "Start"));
        await Load(widget);
        Assert.Equal(6, Get<int>(widget, "Start"));
        count = 6;
        await Load(widget);
        Assert.Equal(3, Get<int>(widget, "Start"));
        widget.Context = widget.Context with { ResourceId = "test" };
        await Load(widget);
        Assert.Equal(0, Get<int>(widget, "Start"));
        Move(1);
        count = 0;
        await Load(widget);
        Assert.Equal(0, Get<int>(widget, "Start"));
    }

    [Fact]
    public async Task ResourcePreviewAndMetricsUseOnlyOwnedRuntimeProducersWithMatchingScope()
    {
        var attributes = new Dictionary<string, string> { [TelemetryAttributeNames.ScopeResourceId] = "test" };
        var span = new TraceSpan("trace", "span", null, "Handle work", "replica", "API", "Server", "Ok",
            DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(20), attributes);
        using var widget = Create(() => Task.FromResult<IReadOnlyList<TraceSpan>>([]));
        var owner = widget.Context.Resources.Single();
        var replica = owner with { Id = "replica", OwnerResourceId = owner.Id, ManagementMode = ResourceManagementMode.RuntimeManaged };
        Resource[] resources = [owner, replica, replica with { Id = "other", OwnerResourceId = "other-owner" }];
        widget.Context = widget.Context with { ResourceId = owner.Id, ReadableResources = resources };
        var manager = typeof(SignalsWidget).GetProperty("Traces", Flags)!.GetValue(widget)!;
        ((ResourceHealthLoadingTests.ManagerProxy)manager).Handler = (_, args) =>
            Task.FromResult<IReadOnlyList<TraceSpan>>(args![0] is TraceQuery { ResourceId: null, Scope.ScopeResourceId: "test" }
                ? [span, span with { TraceId = "foreign", ResourceId = "other" }, span with { TraceId = "unscoped", Attributes = null }]
                : []);

        await Load(widget);
        Assert.Equal("Handle work", SingleEntryProperty(widget, "Text"));

        var point = new MetricPoint("requests", replica.Id, "API", 1, DateTimeOffset.UtcNow, Attributes: attributes);
        var metrics = DispatchProxy.Create<IMetricManager, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)metrics).Handler = (_, args) =>
            Task.FromResult<IReadOnlyList<MetricPoint>>(args![0] is MetricQuery { ResourceId: null, Scope.ScopeResourceId: "test" }
                ? [point, point with { ResourceId = "other" }, point with { Attributes = null }]
                : []);
        Assert.Equal(point, Assert.Single(await RuntimeTelemetry.ReadPointsAsync(metrics,
            new MetricQuery(ResourceId: owner.Id), resources, CancellationToken.None)));
    }

    [Fact]
    public async Task TracePreviewOrdersNewestFirstAndLinksToExactTrace()
    {
        var older = new TraceSpan("trace/old", "old", null, "Older", "test", "Test", "Server", "Ok", DateTimeOffset.UtcNow.AddDays(-1), TimeSpan.FromMilliseconds(20));
        var newer = older with { TraceId = "trace/new?value=1", SpanId = "new", Name = "Newer", Status = "Error", ResourceId = "TEST", StartTime = DateTimeOffset.UtcNow };
        using var widget = Create(() => Task.FromResult<IReadOnlyList<TraceSpan>>([older, newer, newer with { ResourceId = "invisible" }]));
        await Load(widget);
        var items = Get<System.Collections.IList>(widget, "Items");
        Assert.Equal(2, items.Count);
        Assert.StartsWith("Newer", items[0]!.GetType().GetProperty("Text")!.GetValue(items[0]) as string);
        Assert.Equal("/telemetry/traces?traceId=trace%2Fnew%3Fvalue%3D1&spanId=new", items[0]!.GetType().GetProperty("Href")!.GetValue(items[0]));
        Assert.Equal("/telemetry/traces?traceId=trace%2Fold", items[1]!.GetType().GetProperty("Href")!.GetValue(items[1]));
        Assert.Equal(ResourceSignalSeverity.Error, items[0]!.GetType().GetProperty("Severity")!.GetValue(items[0]));
        Assert.Equal("Ok", items[1]!.GetType().GetProperty("Status")!.GetValue(items[1]));
        Assert.Equal(older.StartTime, items[1]!.GetType().GetProperty("Time")!.GetValue(items[1]));
    }

    [Fact]
    public async Task ResourceTracePreviewGroupsVisibleSpansAndLinksToScopedWaterfall()
    {
        var root = new TraceSpan("trace/1", "root", null, "Checkout", "test", "API", "Server", "Ok",
            DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(30));
        var child = root with { SpanId = "child", ParentSpanId = "root", Name = "Reserve", Status = "Error",
            StartTime = root.StartTime.AddMilliseconds(10), Duration = TimeSpan.FromMilliseconds(10) };
        using var widget = Create(() => Task.FromResult<IReadOnlyList<TraceSpan>>([
            child, child, root, child with { SpanId = "hidden", ResourceId = "other", Duration = TimeSpan.FromSeconds(5) }]));
        var resource = widget.Context.Resources.Single();
        widget.Context = widget.Context with { ResourceId = "test", Resources = [resource, resource with { Id = "other" }] };
        await Load(widget);
        Assert.Equal("Checkout", SingleEntryProperty(widget, "Text"));
        Assert.Equal("/resources/test/traces?traceId=trace%2F1&spanId=child", SingleEntryProperty(widget, "Href"));
        Assert.Equal(ResourceSignalSeverity.Warning, SingleEntryProperty(widget, "Severity"));
        var summary = SingleEntryProperty(widget, "Trace")!;
        Assert.Equal(2, summary.GetType().GetProperty("SpanCount")!.GetValue(summary));
        Assert.Equal(TimeSpan.FromMilliseconds(30), summary.GetType().GetProperty("Duration")!.GetValue(summary));
    }

    [Fact]
    public async Task AttentionLinkTargetsFirstVisibleFailureUnlessEntryFailed()
    {
        var root = new TraceSpan("order", "root", null, "Checkout", "test", "API", "Server", "Ok",
            DateTimeOffset.UtcNow, TimeSpan.FromSeconds(1));
        var child = root with { SpanId = "stock/1", ParentSpanId = "root", Status = "Error",
            StartTime = root.StartTime.AddMilliseconds(10) };
        using var widget = Create(() => Task.FromResult<IReadOnlyList<TraceSpan>>([
            child with { SpanId = "later", StartTime = root.StartTime.AddMilliseconds(20) },
            child with { SpanId = "hidden", ResourceId = "private", StartTime = root.StartTime },
            child, root]));
        await Load(widget);
        Assert.Equal("/telemetry/traces?traceId=order&spanId=stock%2F1", SingleEntryProperty(widget, "Href"));
        root = root with { Status = "Error" };
        await Load(widget);
        Assert.Equal("/telemetry/traces?traceId=order&spanId=root", SingleEntryProperty(widget, "Href"));
    }

    [Fact]
    public async Task TracePreviewLimitAppliesToDistinctRequests()
    {
        var now = DateTimeOffset.UtcNow;
        var spans = Enumerable.Range(1, 10).SelectMany(i => Enumerable.Range(1, 3).Select(j =>
            new TraceSpan($"trace-{i}", $"span-{j}", null, $"Request {i}", "test", "API", "Server", "Ok",
                now.AddSeconds(i), TimeSpan.FromSeconds(1)))).ToArray();
        using var widget = Create(() => Task.FromResult<IReadOnlyList<TraceSpan>>(spans));
        await Load(widget);
        var items = Get<System.Collections.IList>(widget, "Items").Cast<object>().ToArray();
        Assert.Equal(Enumerable.Range(3, 8).Reverse().Select(i => $"Request {i}"),
            items.Select(item => item.GetType().GetProperty("Text")!.GetValue(item) as string));
    }

    [Fact]
    public void OlderEntriesIncludeDateAndTodaysEntriesRemainCompact()
    {
        var format = typeof(SignalsWidget).GetMethod("FormatTime", BindingFlags.NonPublic | BindingFlags.Static)!;
        var today = DateTimeOffset.Now;
        var yesterday = today.AddDays(-1);
        Assert.Equal(today.ToLocalTime().ToString("HH:mm:ss"), format.Invoke(null, [today]));
        Assert.Equal(yesterday.ToLocalTime().ToString("g"), format.Invoke(null, [yesterday]));
    }

    [Fact]
    public async Task SystemActivityLinksOnlyVisibleResourcesAndOmitsRedundantResourceLinksInDetail()
    {
        using var widget = Create(() => Task.FromResult<IReadOnlyList<TraceSpan>>([]));
        widget.Kind = "activity";
        var events = DispatchProxy.Create<IResourceEventManager, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)events).Handler = (_, _) =>
            Task.FromResult<IReadOnlyList<ResourceEvent>>([
                new("TEST", "start", "Delayed", DateTimeOffset.UtcNow, Severity: ResourceSignalSeverity.Warning, TraceId: "order"),
                new("hidden", "start", "Private", DateTimeOffset.UtcNow)]);
        typeof(SignalsWidget).GetProperty("Events", Flags)!.SetValue(widget, events);
        await Load(widget);
        Assert.Equal("Test", SingleEntryProperty(widget, "Source"));
        Assert.Equal("/resources/test/activity", SingleEntryProperty(widget, "SourceHref"));
        Assert.Equal("/telemetry/traces?traceId=order", SingleEntryProperty(widget, "TraceHref"));
        Assert.Equal(ResourceSignalSeverity.Warning, SingleEntryProperty(widget, "Severity"));
        widget.Context = widget.Context with { ResourceId = "test" };
        await Load(widget);
        Assert.Null(SingleEntryProperty(widget, "SourceHref"));
        Assert.Equal("/resources/test/traces?traceId=order", SingleEntryProperty(widget, "TraceHref"));
    }

    [Fact]
    public async Task LogPreviewOpensReadableSourcesAndLinksToSelectedStream()
    {
        using var widget = Create(() => Task.FromResult<IReadOnlyList<TraceSpan>>([]));
        widget.Kind = "logs";
        widget.Context = widget.Context with { ResourceId = "test" };
        var logs = DispatchProxy.Create<ILogManager, ResourceHealthLoadingTests.ManagerProxy>();
        var session = DispatchProxy.Create<ILogSession, ResourceHealthLoadingTests.ManagerProxy>();
        var source = new LogSource("api/1&2", "Orders", "Provider", "API", LogSourceKind.Resource);
        ((ResourceHealthLoadingTests.ManagerProxy)(object)session).Handler = (method, _) =>
            method.Name == nameof(ILogSession.ReadAsync)
                ? Task.FromResult<IReadOnlyList<LogSessionEntry>>([
                    new(source.Id, new(DateTimeOffset.UtcNow, "Failed", "Critical", TraceId: "t/1", SpanId: "s?2")),
                    new("other", new(DateTimeOffset.UtcNow, "Unrelated"))])
                : ValueTask.CompletedTask;
        LogSessionOptions? options = null;
        ((ResourceHealthLoadingTests.ManagerProxy)(object)logs).Handler = (method, args) =>
        {
            if (method.Name == nameof(ILogManager.ListLogSourcesAsync))
                return Task.FromResult<IReadOnlyList<LogSource>>([
                    source with { Id = "live", Capabilities = LogSourceCapabilities.Stream }, source]);
            options = (LogSessionOptions)args![0]!;
            return ValueTask.FromResult<ILogSession?>(session);
        };
        typeof(SignalsWidget).GetProperty("Logs", Flags)!.SetValue(widget, logs);
        await Load(widget);
        Assert.Equal(source.Id, Assert.Single(options!.SourceIds));
        Assert.Equal("Orders", SingleEntryProperty(widget, "Source"));
        Assert.Equal("/resources/test/logs?logSourceId=api%2F1%262", SingleEntryProperty(widget, "SourceHref"));
        Assert.Equal("/resources/test/traces?traceId=t%2F1&spanId=s%3F2", SingleEntryProperty(widget, "TraceHref"));
        Assert.Equal(ResourceSignalSeverity.Error, SingleEntryProperty(widget, "Severity"));
    }

    [Theory]
    [InlineData("api", true)]
    [InlineData("worker", false)]
    public async Task RepeatedSourceLinksCollapseOnlyForTheSameStream(string secondId, bool shared)
    {
        using var widget = Create(() => Task.FromResult<IReadOnlyList<TraceSpan>>([]));
        widget.Kind = "logs";
        var logs = DispatchProxy.Create<ILogManager, ResourceHealthLoadingTests.ManagerProxy>();
        var session = DispatchProxy.Create<ILogSession, ResourceHealthLoadingTests.ManagerProxy>();
        var source = new LogSource("api", "Output", "Provider", "API", LogSourceKind.Resource);
        ((ResourceHealthLoadingTests.ManagerProxy)(object)logs).Handler = (method, _) =>
            method.Name == nameof(ILogManager.ListLogSourcesAsync)
                ? Task.FromResult<IReadOnlyList<LogSource>>([source, source with { Id = "worker" }])
                : ValueTask.FromResult<ILogSession?>(session);
        ((ResourceHealthLoadingTests.ManagerProxy)(object)session).Handler = (method, _) =>
            method.Name == nameof(ILogSession.ReadAsync)
                ? Task.FromResult<IReadOnlyList<LogSessionEntry>>([
                    new(source.Id, new(DateTimeOffset.UtcNow, "First", "Info")),
                    new(secondId, new(DateTimeOffset.UtcNow, "Second", "Info"))])
                : ValueTask.CompletedTask;
        typeof(SignalsWidget).GetProperty("Logs", Flags)!.SetValue(widget, logs);
        await Load(widget);
        Assert.Equal(2, Get<System.Collections.IList>(widget, "Items").Count);
        var common = typeof(SignalsWidget).GetProperty("SharedLogSource", Flags)!.GetValue(widget);
        Assert.Equal(shared, common is not null);
    }

    private static object? SingleEntryProperty(SignalsWidget widget, string name)
    {
        var entry = Assert.Single(Get<System.Collections.IList>(widget, "Items").Cast<object>());
        return entry.GetType().GetProperty(name)!.GetValue(entry);
    }

    private static SignalsWidget Create(Func<Task<IReadOnlyList<TraceSpan>>> lookup)
    {
        var widget = new SignalsWidget { Kind = "traces", Context = new([new Resource("test", "Test", "test", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, [])], null, null, false, null, null, r => r.Name) };
        var traces = DispatchProxy.Create<ITraceManager, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)traces).Handler = (_, _) => lookup();
        var auth = DispatchProxy.Create<ICloudShellAuthorizationService, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)auth).Handler = (_, _) => true;
        typeof(SignalsWidget).GetProperty("Traces", Flags)!.SetValue(widget, traces);
        typeof(SignalsWidget).GetProperty("Authorization", Flags)!.SetValue(widget, auth);
        return widget;
    }
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static T Get<T>(object widget, string name) => (T)typeof(SignalsWidget).GetField(name, Flags)!.GetValue(widget)!;
    private static Task Load(object widget) => (Task)typeof(SignalsWidget).GetMethod("LoadAsync", Flags)!.Invoke(widget, null)!;
}
