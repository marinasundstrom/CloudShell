using System.Reflection;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages;
using CloudShell.Hosting.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class RabbitMQWidgetLoadingTests
{
    [Fact]
    public async Task BrokerSwitchClearsCountersAndRejectsLatePreviousResponse()
    {
        var provider = new PendingProvider();
        using var widget = new RabbitMQOverviewWidget();
        SetProvider(widget, provider);
        SetContext(widget, "broker:first");
        var initial = Load(widget);
        SetContext(widget, "broker:first");
        await Load(widget);
        Assert.Single(provider.Requests);
        var first = Snapshot(10);
        provider.Requests[0].SetResult(first);
        await initial;
        Assert.Same(first, Field(widget, "Snapshot"));

        var refresh = Load(widget);
        Assert.Same(first, Field(widget, "Snapshot")); // Keep counters during same-broker refresh.
        SetContext(widget, "broker:second");
        var secondLoad = Load(widget);
        Assert.Null(Field(widget, "Snapshot")); // Never label the first broker's values as the second's.
        var second = Snapshot(20);
        provider.Requests[2].SetResult(second);
        await secondLoad;
        provider.Requests[1].SetResult(Snapshot(99)); // Provider ignores cancellation.
        await refresh;
        Assert.Same(second, Field(widget, "Snapshot"));
    }

    [Fact]
    public async Task BrokerSwitchClearsPreviousBrokerFailure()
    {
        var provider = new PendingProvider();
        using var widget = new RabbitMQOverviewWidget();
        SetProvider(widget, provider);
        SetContext(widget, "broker:first");
        var firstLoad = Load(widget);
        provider.Requests[0].SetResult(RabbitMQBrokerDashboardResult.Unavailable("/", "First broker offline"));
        await firstLoad;
        Assert.NotNull(Field(widget, "Error"));
        SetContext(widget, "broker:second");
        var secondLoad = Load(widget);
        Assert.Null(Field(widget, "Error"));
        Assert.Null(Field(widget, "Snapshot"));
        provider.Requests[1].SetResult(Snapshot(5));
        await secondLoad;
        Assert.Null(Field(widget, "Error"));
    }

    private static RabbitMQBrokerDashboardResult Snapshot(long ready) =>
        new("/", RabbitMQBrokerDashboardTotals.Empty with { MessagesReady = ready }, [], [], DateTimeOffset.UtcNow);

    private static void SetContext(RabbitMQOverviewWidget widget, string id)
    {
        var resource = new Resource(id, id, "RabbitMQ", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, []);
        typeof(RabbitMQOverviewWidget).GetProperty("Context")!.SetValue(widget,
            new OperationsWorkspaceContext([resource], resource, id, false, null, null, r => r.Name));
    }

    private static void SetProvider(RabbitMQOverviewWidget widget, PendingProvider provider) =>
        typeof(RabbitMQOverviewWidget).GetProperty("DashboardProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(widget, provider);

    private static object? Field(RabbitMQOverviewWidget widget, string name) =>
        typeof(RabbitMQOverviewWidget).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(widget);

    private static Task Load(RabbitMQOverviewWidget widget) =>
        (Task)typeof(RabbitMQOverviewWidget).GetMethod("OnParametersSetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(widget, null)!;

    private sealed class PendingProvider : IRabbitMQBrokerDashboardProvider
    {
        public List<TaskCompletionSource<RabbitMQBrokerDashboardResult>> Requests { get; } = [];
        public Task<RabbitMQBrokerDashboardResult> GetDashboardAsync(Resource resource, CancellationToken cancellationToken = default)
        {
            var request = new TaskCompletionSource<RabbitMQBrokerDashboardResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Requests.Add(request);
            return request.Task;
        }
    }
}
