using System.Reflection;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages;

namespace CloudShell.Abstractions.Tests;

public sealed class RabbitMQWidgetRefreshTests
{
    [Fact]
    public async Task FailedRefreshRetainsCountersAndRetryReplacesThem()
    {
        var snapshot = Snapshot(12);
        var result = snapshot;
        using var widget = Create(() => Task.FromResult(result));
        await Load(widget);
        result = RabbitMQBrokerDashboardResult.Unavailable("/", "private provider details");
        await Load(widget);
        Assert.Same(snapshot, Get(widget, "Snapshot"));
        Assert.DoesNotContain("private provider details", (string)Get(widget, "Error")!);
        result = Snapshot(24);
        await Load(widget);
        Assert.Same(result, Get(widget, "Snapshot"));
        Assert.Null(Get(widget, "Error"));
    }

    [Fact]
    public async Task PendingRequestShowsLoadingAndLateResponseCannotReplaceNewResource()
    {
        var pending = new TaskCompletionSource<RabbitMQBrokerDashboardResult>();
        var calls = 0;
        var current = Snapshot(24);
        using var widget = Create(() => ++calls == 1 ? pending.Task : Task.FromResult(current));
        var load = Load(widget);
        Assert.True(((CloudShell.Components.PanelRefresh)Get(widget, "Refresh")!).IsLoading);
        widget.Context = new([], Resource("second"), "second", false, null, null, r => r.Name);
        await Load(widget);
        pending.SetResult(Snapshot(12));
        await load;
        Assert.Same(current, Get(widget, "Snapshot"));
        Assert.False(((CloudShell.Components.PanelRefresh)Get(widget, "Refresh")!).IsLoading);
    }

    private static RabbitMQOverviewWidget Create(Func<Task<RabbitMQBrokerDashboardResult>> lookup)
    {
        var widget = new RabbitMQOverviewWidget { Context = new([], Resource("first"), "first", false, null, null, r => r.Name) };
        var provider = DispatchProxy.Create<IRabbitMQBrokerDashboardProvider, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)provider).Handler = (_, _) => lookup();
        typeof(RabbitMQOverviewWidget).GetProperty("DashboardProvider", Flags)!.SetValue(widget, provider);
        return widget;
    }
    private static Resource Resource(string id) => new(id, id, "test", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, []);
    private static RabbitMQBrokerDashboardResult Snapshot(long ready) => new("/", RabbitMQBrokerDashboardTotals.Empty with { MessagesReady = ready }, [], [], DateTimeOffset.UtcNow);
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object? Get(object widget, string name) => typeof(RabbitMQOverviewWidget).GetField(name, Flags)!.GetValue(widget);
    private static Task Load(object widget) => (Task)typeof(RabbitMQOverviewWidget).GetMethod("LoadAsync", Flags)!.Invoke(widget, null)!;
}
