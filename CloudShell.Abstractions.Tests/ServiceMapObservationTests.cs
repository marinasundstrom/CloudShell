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

    private static TraceSpan Span(string id, string? parent, string resource, string service) =>
        new("trace", id, parent, "Operation", resource, service, "Server", "Ok", DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(20));

    private static object Build(params TraceSpan[] spans) => typeof(ServiceDependencyGraph)
        .GetMethod("BuildGraph", BindingFlags.NonPublic | BindingFlags.Static)!
        .Invoke(null, new object[] { Array.Empty<Resource>(), spans, "traces", ResourceManagerDisplaySelection.Default })!;

    private static object? Value(object instance, string name) => instance.GetType().GetProperty(name)!.GetValue(instance);
    private static object[] Items(object instance, string name) => ((IEnumerable)Value(instance, name)!).Cast<object>().ToArray();
}
