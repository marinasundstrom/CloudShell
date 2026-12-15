using System.Collections;
using System.Reflection;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.ResourceManager;
using CloudShell.Hosting.Components.Pages.Observability;

namespace CloudShell.Abstractions.Tests;

public sealed class ServiceMapObservationTests
{
    [Fact]
    public void PathLinksSeparateLatestCallFromLatestFailedChild()
    {
        var root = Span("root", null, "client", "Client");
        var failed = Span("failed/1", "root", "api", "API") with { Status = "Error" };
        var graph = Build(root,
            failed with { SpanId = "ok", Status = "Ok", StartTime = failed.StartTime.AddSeconds(1) },
            failed,
            failed with { SpanId = "old", StartTime = failed.StartTime.AddSeconds(-1) });
        var edge = Assert.Single(Items(graph, "Edges"));
        Assert.Equal("ok", Value(Value(edge, "LatestCall")!, "SpanId"));
        var route = typeof(ServiceDependencyGraph)
            .GetMethod("BuildTraceRoute", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [Value(edge, "LatestError")]);
        Assert.Equal("/telemetry/traces?traceId=trace&spanId=failed%2F1", route);
    }

    [Fact]
    public void PathRankingSeparatesVolumeLatencyAndFailures()
    {
        var graph = Build(
            Span("root", null, "client", "Client"),
            Span("a", "root", "api", "API"),
            Span("b", "root", "api", "API"),
            Span("c", "root", "api", "API"),
            Span("d", "root", "worker", "Worker") with { Status = "Error" },
            Span("e", "root", "worker", "Worker") with { Status = "Error" },
            Span("f", "root", "db", "Database") with { Duration = TimeSpan.FromSeconds(2) });
        var order = typeof(ServiceDependencyGraph)
            .GetMethod("OrderPaths", BindingFlags.NonPublic | BindingFlags.Static)!;
        string[] Targets(string key, bool errorsOnly = false) =>
            ((IEnumerable)order.Invoke(null, [graph, key, errorsOnly])!).Cast<object>()
                .Select(edge => (string)Value(Value(edge, "Target")!, "Label")!).ToArray();

        Assert.Equal(["API", "Worker", "Database"], Targets("calls"));
        Assert.Equal(["Database", "API", "Worker"], Targets("latency"));
        Assert.Equal(["Worker", "API", "Database"], Targets("errors"));
        Assert.Equal(["Worker"], Targets("latency", true));
    }

    [Fact]
    public void FocusedServiceIncludesDirectCallersAndCalleesWithoutUnrelatedTraffic()
    {
        var graph = Build(
            Span("root", null, "client", "Client"),
            Span("api", "root", "api", "API"),
            Span("worker", "api", "worker", "Worker"),
            Span("db", "worker", "db", "Database"));
        var focus = typeof(ServiceDependencyGraph)
            .GetMethod("ConnectedServices", BindingFlags.NonPublic | BindingFlags.Static)!;
        var scoped = focus.Invoke(null, [graph, "service:API"])!;
        Assert.Equal(2, Items(scoped, "Edges").Length);
        Assert.Equal(["API", "Client", "Worker"], Items(scoped, "Nodes").Select(node => (string)Value(node, "Label")!));
        Assert.Same(graph, focus.Invoke(null, [graph, null]));
    }

    [Fact]
    public void StandaloneObservedServiceRemainsVisibleWithoutRegistration()
    {
        var graph = Build(Span("root", null, "external", "External API"));
        var node = Assert.Single(Items(graph, "Nodes"));
        Assert.Equal("External API", Value(node, "Label"));
        Assert.Empty(Items(graph, "Edges"));
    }

    [Fact]
    public void MissingParentStillShowsDetectedServiceWithoutInventingConnection()
    {
        var graph = Build(Span("child", "unobserved", "worker", "Worker"));
        Assert.Single(Items(graph, "Nodes"));
        Assert.Empty(Items(graph, "Edges"));
    }

    [Fact]
    public void UnnamedServicesUseResourceIdentityForConnections()
    {
        var graph = Build(Span("parent", null, "api", ""), Span("child", "parent", "worker", ""));
        Assert.Equal(2, Items(graph, "Nodes").Length);
        Assert.Single(Items(graph, "Edges"));
    }

    [Fact]
    public void DuplicateChildSpanDoesNotInflateObservedConnectionCount()
    {
        var child = Span("child", "parent", "worker", "Worker");
        var graph = Build(Span("parent", null, "api", "API"), child, child);
        var edge = Assert.Single(Items(graph, "Edges"));
        Assert.Equal(1, Value(edge, "TraceSpanCount"));
    }

    [Fact]
    public void InternalWorkWithinAServiceDoesNotCreateSelfConnection()
    {
        var graph = Build(Span("parent", null, "api", "API"), Span("child", "parent", "api", "API"));
        Assert.Single(Items(graph, "Nodes"));
        Assert.Empty(Items(graph, "Edges"));
    }

    [Fact]
    public void ObservationWindowExcludesOldAndFutureSpansAndDeduplicatesWithinTraces()
    {
        var now = DateTimeOffset.UtcNow;
        var current = Span("current", null, "api", "API") with { StartTime = now.AddSeconds(-20) };
        var boundary = current with { SpanId = "boundary", StartTime = now.AddMinutes(-5) };
        var old = current with { SpanId = "old", StartTime = now.AddMinutes(-6) };
        var future = current with { SpanId = "future", StartTime = now.AddSeconds(1) };
        var otherTrace = current with { TraceId = "other" };
        var result = (IReadOnlyList<TraceSpan>)typeof(ServiceDependencyGraph)
            .GetMethod("SelectWindowSpans", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { new[] { current, current, boundary, old, future, otherTrace }, now })!;
        Assert.Equal(3, result.Count);
        Assert.Contains(boundary, result);
        Assert.Contains(otherTrace, result);
        Assert.DoesNotContain(old, result);
        Assert.DoesNotContain(future, result);
    }

    [Fact]
    public void ConnectionLatencyIncludesTailAndErrorCounts()
    {
        var spans = new List<TraceSpan>();
        for (var index = 1; index <= 20; index++)
        {
            spans.Add(Span($"parent-{index}", null, "api", "API"));
            spans.Add(Span($"child-{index}", $"parent-{index}", "worker", "Worker") with
            {
                Duration = TimeSpan.FromMilliseconds(index * 10),
                Status = index == 20 ? "Error" : "Ok"
            });
        }
        var edge = Assert.Single(Items(Build(spans.ToArray()), "Edges"));
        Assert.Equal(TimeSpan.FromMilliseconds(105), Value(edge, "AverageDuration"));
        Assert.Equal(TimeSpan.FromMilliseconds(190), Value(edge, "P95Duration"));
        Assert.Equal(1, Value(edge, "ErrorSpanCount"));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(30, true)]
    [InlineData(31, false)]
    [InlineData(120, false)]
    [InlineData(-1, false)]
    public void RecentActivityHasSeparateThresholdFromTopologyRetention(int secondsAgo, bool expected)
    {
        var now = DateTimeOffset.UtcNow;
        var result = typeof(ServiceDependencyGraph).GetMethod("IsRecentlyActive", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { now.AddSeconds(-secondsAgo), now });
        Assert.Equal(expected, result);
    }

    [Fact]
    public void IdleConnectionRetainsLatestRequestTimestamp()
    {
        var now = DateTimeOffset.UtcNow;
        var child = Span("child", "parent", "worker", "Worker") with { StartTime = now.AddMinutes(-2) };
        var edge = Assert.Single(Items(Build(Span("parent", null, "api", "API"), child), "Edges"));
        Assert.Equal(child.StartTime, Value(edge, "LastRequestAt"));
    }

    [Fact]
    public void TrafficAnimationIntensityGrowsWithObservedRateAndIsBounded()
    {
        var method = typeof(ServiceDependencyGraph).GetMethod("GetFlowIntensity", BindingFlags.NonPublic | BindingFlags.Static)!;
        double Intensity(int count) => (double)method.Invoke(null, new object[] { count })!;
        Assert.Equal(0d, Intensity(0));
        Assert.Equal(0d, Intensity(-1));
        Assert.True(Intensity(1) < Intensity(30));
        Assert.True(Intensity(30) < Intensity(300));
        Assert.True(Intensity(300) < Intensity(1000));
        Assert.Equal(1d, Intensity(int.MaxValue));
    }

    [Fact]
    public void TopRequestPathsPrioritizeTrafficAndLimitSidebarToTen()
    {
        var spans = new List<TraceSpan> { Span("parent", null, "gateway", "Gateway") };
        for (var index = 0; index < 12; index++)
            for (var request = 0; request <= index; request++)
                spans.Add(Span($"child-{index}-{request}", "parent", $"service-{index}", $"Service {index:00}"));
        var graph = Build(spans.ToArray());
        var paths = ((IEnumerable)typeof(ServiceDependencyGraph).GetMethod("SelectTopPaths", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new[] { graph })!).Cast<object>().ToArray();
        Assert.Equal(10, paths.Length);
        Assert.Equal(12, Value(paths[0], "TraceSpanCount"));
        Assert.Equal(3, Value(paths[^1], "TraceSpanCount"));
    }

    [Fact]
    public void ObservedTraceDoesNotClaimServiceHealthOrCurrentActivity()
    {
        var node = Assert.Single(Items(Build(Span("root", null, "external", "External API")), "Nodes"));
        Assert.Equal("Traces observed", Value(node, "StatusLabel"));
        Assert.Equal("info", Value(node, "StatusKind"));
    }

    [Theory]
    [InlineData(1, "1 error span")]
    [InlineData(3, "3 error spans")]
    public void NodeStatusCountsOnlyFailedSpans(int errors, string label)
    {
        var spans = Enumerable.Range(0, errors + 1)
            .Select(i => Span($"span-{i}", null, "api", "API") with { Status = i == 0 ? "Ok" : "Error" })
            .ToArray();
        var node = Assert.Single(Items(Build(spans), "Nodes"));
        Assert.Equal(label, Value(node, "StatusLabel"));
        Assert.Equal("error", Value(node, "StatusKind"));
    }

    private static TraceSpan Span(string id, string? parent, string resource, string service) =>
        new("trace", id, parent, "Operation", resource, service, "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(20));

    private static object Build(params TraceSpan[] spans) => typeof(ServiceDependencyGraph)
        .GetMethod("BuildGraph", BindingFlags.NonPublic | BindingFlags.Static)!
        .Invoke(null, new object[] { Array.Empty<Resource>(), spans, "traces", ResourceManagerDisplaySelection.Default })!;

    private static object? Value(object instance, string name) => instance.GetType().GetProperty(name)!.GetValue(instance);
    private static object[] Items(object instance, string name) => ((IEnumerable)Value(instance, name)!).Cast<object>().ToArray();
}
