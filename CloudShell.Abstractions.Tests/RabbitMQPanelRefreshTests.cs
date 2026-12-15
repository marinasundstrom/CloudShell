using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages;

namespace CloudShell.Abstractions.Tests;

public sealed class RabbitMQPanelRefreshTests
{
    [Fact]
    public void QueueLinkEscapesBrokerAndQueueNamesIndependently()
    {
        var href = typeof(RabbitMQDashboard).Assembly
            .GetType("CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages.BrokerQueues")!
            .GetMethod("DetailsHref", BindingFlags.Static | BindingFlags.NonPublic)!;
        Assert.Equal("/resources/broker%3Aone/broker-status?queue=jobs%2Fwest%26east%23urgent",
            href.Invoke(null, ["broker:one", "jobs/west&east#urgent"]));
    }

    [Fact]
    public void RatePreviewBreaksAtMissingReadingsAndRetainsReportedZero()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(RabbitMQDashboard).Assembly
            .GetType("CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages.BrokerRatePreview")!;
        var start = DateTimeOffset.UtcNow;
        RabbitMQBrokerThroughputSample[] samples =
        [
            new(start, 0, null, null),
            new(start.AddSeconds(5), null, 2, null),
            new(start.AddSeconds(10), 4, 3, null)
        ];
        var preview = Activator.CreateInstance(type, flags, null, [samples], null)!;
        string Path(string property) => (string)type.GetProperty(property, flags)!.GetValue(preview)!;
        Assert.Equal("M4 96h0M396 4h0", Path("Publish"));
        Assert.Equal("M200 50L396 27", Path("Delivery"));
        Assert.Empty(Path("Acknowledgement"));
    }

    [Fact]
    public void WaitingQueuesRequireReportedReadyMessagesAndZeroConsumers()
    {
        var queue = new RabbitMQQueueDashboardInfo("orders", "/", "running", 5, 5, 0, 0, null, null, null);
        RabbitMQQueueDashboardInfo[] queues =
        [
            queue,
            queue with { Name = "orders.archive", Messages = 20, MessagesReady = 20 },
            queue with { Name = "billing" },
            queue with { Name = "active", Consumers = 1 },
            queue with { Name = "empty", MessagesReady = 0 },
            queue with { Name = "unknown-ready", MessagesReady = null },
            queue with { Name = "unknown-consumers", Consumers = null }
        ];
        var select = typeof(RabbitMQDashboard).Assembly
            .GetType("CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages.BrokerQueues")!
            .GetMethod("Select", BindingFlags.Static | BindingFlags.NonPublic)!;
        string[] Names(string search, bool waiting) =>
            ((RabbitMQQueueDashboardInfo[])select.Invoke(null, [queues, search, waiting])!).Select(q => q.Name).ToArray();

        Assert.Equal(["orders.archive", "billing", "orders"], Names("", true));
        Assert.Equal(["orders.archive", "orders"], Names("  ORDERS ", true));
        Assert.Equal(["orders", "orders.archive"], Names("orders", false));
        Assert.Equal(["unknown-consumers", "unknown-ready"], Names("unknown", false));
    }

    [Fact]
    public void TopologyFilterFindsObjectsAndRelatedBindingsWithoutChangingTheSnapshot()
    {
        var data = new RabbitMQBrokerTopologyResult("/",
            [new("orders", "/", true, false, false, "running", 12, 1, "quorum")],
            [new("", "/", "direct", true, false, false), new("events", "/", "topic", true, false, false)],
            [new("events", "/", "orders", "queue", "region.west", "message-priority")],
            DateTimeOffset.UtcNow);
        var filter = typeof(RabbitMQTopology).GetMethod("Filter", BindingFlags.Static | BindingFlags.NonPublic)!;
        RabbitMQBrokerTopologyResult Find(string text) => (RabbitMQBrokerTopologyResult)filter.Invoke(null, [data, text])!;

        Assert.Single(Find("ORDERS").Queues);
        Assert.Single(Find("orders").Bindings);
        Assert.Single(Find("events").Exchanges);
        Assert.Single(Find("events").Bindings);
        Assert.Single(Find("default").Exchanges);
        Assert.Single(Find("west").Bindings);
        Assert.Single(Find("priority").Bindings);
        Assert.Empty(Find("missing").Bindings);
        Assert.Same(data, Find(""));
        Assert.Equal(2, data.Exchanges.Count);
    }

    [Fact]
    public async Task BrokerStatusRetainsResultsOnlyForCurrentBroker()
    {
        await using var component = new RabbitMQDashboard();
        await Verify<IRabbitMQBrokerDashboardProvider, RabbitMQBrokerDashboardResult>(component, "Dashboard",
            () => new("/", RabbitMQBrokerDashboardTotals.Empty, [], [], DateTimeOffset.UtcNow),
            RabbitMQBrokerDashboardResult.Unavailable("/", "private details"));
    }

    [Fact]
    public async Task TopologyRetainsResultsOnlyForCurrentBroker()
    {
        using var component = new RabbitMQTopology();
        await Verify<IRabbitMQBrokerTopologyProvider, RabbitMQBrokerTopologyResult>(component, "Topology",
            () => new("/", [], [], [], DateTimeOffset.UtcNow),
            RabbitMQBrokerTopologyResult.Unavailable("/", "private details"));
    }

    private static async Task Verify<TProvider, TResult>(object component, string name, Func<TResult> snapshot, TResult failure)
        where TProvider : class where TResult : class
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = component.GetType();
        var panel = type.GetField("Panel", flags)!.GetValue(component)!;
        bool Failed() => (bool)panel.GetType().GetProperty("Failed")!.GetValue(panel)!;
        object? Data() => type.GetProperty(name, flags)!.GetValue(component);
        Task Load(string id)
        {
            type.GetProperty("ResourceId")!.SetValue(component, id);
            return (Task)type.GetMethod($"Refresh{name}Async", flags)!.Invoke(component, null)!;
        }

        var manager = DispatchProxy.Create<IResourceManager, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)manager).Handler = (_, args) =>
        {
            var id = (string)args![0]!;
            return Task.FromResult<Resource?>(id == "missing" ? null :
                new Resource(id, id, "test", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, [])
                { TypeId = RabbitMQResourceTypeProvider.ResourceTypeId.ToString() });
        };
        type.GetProperty("ResourceManager", flags)!.SetValue(component, manager);
        var first = snapshot();
        var response = Task.FromResult(first);
        var calls = 0;
        var provider = DispatchProxy.Create<TProvider, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)provider).Handler = (_, _) => { calls++; return response; };
        type.GetProperty(name + "Provider", flags)!.SetValue(component, provider);

        await Load("first");
        response = Task.FromResult(failure);
        await Load("first");
        Assert.True(Failed());
        Assert.Same(first, Data());

        var pending = new TaskCompletionSource<TResult>();
        response = pending.Task;
        var refresh = Load("first");
        await Load("first");
        Assert.Equal(3, calls);
        Assert.Same(first, Data());

        var next = new TaskCompletionSource<TResult>();
        response = next.Task;
        var switched = Load("second");
        Assert.Null(Data());
        Assert.False(Failed());
        var second = snapshot();
        next.SetResult(second);
        await switched;
        pending.SetResult(first);
        await refresh;
        Assert.Same(second, Data());

        response = Task.FromException<TResult>(new InvalidOperationException("private details"));
        await Load("second");
        Assert.True(Failed());
        Assert.Same(second, Data());
        response = Task.FromResult(snapshot());
        await Load("second");
        Assert.False(Failed());
        Assert.Same(await response, Data());
        await Load("missing");
        Assert.Null(Data());
    }
}
