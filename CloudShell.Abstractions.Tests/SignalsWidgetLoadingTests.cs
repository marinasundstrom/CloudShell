using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Operations;
using CloudShell.Hosting.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class SignalsWidgetLoadingTests
{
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
        var items = Get<List<(DateTimeOffset, string)>>(widget, "Items");
        Assert.Single(items);
        var refresh = Load(widget);
        Assert.True(Get<bool>(widget, "IsLoading"));
        Assert.True(Get<bool>(widget, "HasLoaded"));
        Assert.Same(items, Get<object>(widget, "Items"));
        widget.Context = new([], null, "other", false, null, null, r => r.Name);
        var changed = Load(widget);
        Assert.False(Get<bool>(widget, "HasLoaded"));
        pending.SetResult([]);
        await Task.WhenAll(refresh, changed);
        Assert.True(Get<bool>(widget, "HasLoaded"));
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
