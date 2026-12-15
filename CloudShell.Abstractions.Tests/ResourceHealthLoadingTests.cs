using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Pages.Resources;
using CloudShell.Hosting.Components.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceHealthLoadingTests
{
    [Fact]
    public async Task SwitchingResourcesRejectsLateResultsAndKeepsRequestsInTheirOriginalScope()
    {
        var first = new TaskCompletionSource<Resource?>();
        var ids = new List<string>();
        using var view = Create(id => id == "first" ? first.Task : Task.FromResult<Resource?>(Resource(id)), ids);
        Set(view, "ResourceId", "first");
        var oldLoad = Load(view);
        Set(view, "ResourceId", "second");
        await Load(view);
        Assert.Equal("second", ((Resource)Get(view, "Resource")!).Id);
        first.SetResult(Resource("first"));
        await oldLoad;
        Assert.Equal("second", ((Resource)Get(view, "Resource")!).Id);
        Assert.Equal("second", Assert.Single(ids));
    }

    [Fact]
    public async Task FailedRefreshRetainsResultsAndRetryClearsFailure()
    {
        var fail = false;
        using var view = Create(id => fail ? Task.FromException<Resource?>(new Exception("private connection")) : Task.FromResult<Resource?>(Resource(id)), []);
        Set(view, "ResourceId", "first");
        await Load(view);
        var previous = Get(view, "Resource");
        fail = true;
        await Load(view);
        Assert.Same(previous, Get(view, "Resource"));
        Assert.True((bool)Get(view, "LoadFailed")!);
        fail = false;
        await Load(view);
        Assert.False((bool)Get(view, "LoadFailed")!);
    }

    [Fact]
    public async Task PausedAutoRefreshIgnoresParentPollingButAllowsManualRefreshAndResourceChanges()
    {
        var reads = 0;
        using var view = Create(id => { reads++; return Task.FromResult<Resource?>(Resource(id)); }, []);
        Set(view, "ResourceId", "first");
        await Load(view);
        Set(view, "AutoRefresh", false);
        await Load(view);
        Assert.Equal(1, reads);
        await (Task)view.GetType().GetMethod("RefreshHealthAsync", Flags)!.Invoke(view, null)!;
        Assert.Equal(2, reads);
        Set(view, "ResourceId", "second");
        await Load(view);
        Assert.Equal(3, reads);
        Assert.Equal("second", ((Resource)Get(view, "Resource")!).Id);
    }

    [Fact]
    public async Task PendingRefreshesCoalesceAndDisposalRejectsLateResults()
    {
        var pending = new TaskCompletionSource<Resource?>();
        var reads = 0;
        using var view = Create(_ => { reads++; return pending.Task; }, []);
        Set(view, "ResourceId", "first");
        var loading = Load(view);
        await Load(view);
        Assert.Equal(1, reads);
        Assert.True((bool)Get(view, "IsLoading")!);
        view.Dispose();
        pending.SetResult(Resource("first"));
        await loading;
        Assert.Null(Get(view, "Resource"));
    }

    [Fact]
    public async Task HistoryLoadsOnlyWhileExpandedAndCancelsWhenClosed()
    {
        var requests = new List<CancellationToken>();
        var pending = new TaskCompletionSource<IReadOnlyList<ResourceHealthSummary>>();
        var manager = DispatchProxy.Create<IResourceHealthManager, ManagerProxy>();
        ((ManagerProxy)(object)manager).Handler = (_, args) =>
        {
            requests.Add((CancellationToken)args![2]!);
            return pending.Task;
        };
        using var history = new ResourceHealthHistory();
        Set(history, "ResourceId", "api");
        Set(history, "HealthChecks", manager);
        Set(history, "Revision", 1L);
        await Load(history);
        Assert.Empty(requests);

        Task Expand(bool value) => (Task)history.GetType().GetMethod("SetExpandedAsync", Flags)!.Invoke(history, [value])!;
        var first = Expand(true);
        Set(history, "Revision", 2L);
        await Load(history);
        Assert.Single(requests);
        await Expand(false);
        Assert.True(requests[0].IsCancellationRequested);
        pending.SetResult([]);
        await first;
        Assert.Null(Get(history, "snapshots"));

        await Expand(true);
        var previous = Get(history, "snapshots");
        Assert.NotNull(previous);
        pending = new();
        pending.SetException(new Exception("private provider failure"));
        Set(history, "Revision", 3L);
        await Load(history);
        Assert.True((bool)Get(history, "failed")!);
        Assert.Same(previous, Get(history, "snapshots"));
        Assert.Equal(3, requests.Count);
    }

    private static GeneratedResourceHealth Create(Func<string, Task<Resource?>> lookup, List<string> ids)
    {
        var resources = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        ((ManagerProxy)(object)resources).Handler = (_, args) => lookup((string)args![0]!);
        var health = DispatchProxy.Create<IResourceHealthManager, ManagerProxy>();
        ((ManagerProxy)(object)health).Handler = (method, args) =>
        {
            ids.Add((string)args![0]!);
            return method.Name == "ListResourceHealthSnapshotsAsync"
                ? Task.FromResult<IReadOnlyList<ResourceHealthSummary>>([])
                : Task.FromResult<ResourceHealthSummary?>(null);
        };
        var view = new GeneratedResourceHealth();
        Set(view, "ResourceManager", resources);
        Set(view, "HealthChecks", health);
        return view;
    }

    private static Resource Resource(string id) => new(id, id, "test", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, []);
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static void Set(object view, string name, object value) => view.GetType().GetProperty(name, Flags)!.SetValue(view, value);
    private static object? Get(object view, string name) => view.GetType().GetProperty(name, Flags)?.GetValue(view) ?? view.GetType().GetField(name, Flags)?.GetValue(view);
    private static Task Load(object view) => (Task)view.GetType().GetMethod("OnParametersSetAsync", Flags)!.Invoke(view, null)!;

    public class ManagerProxy : DispatchProxy
    {
        public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Handler(method!, args);
    }
}
