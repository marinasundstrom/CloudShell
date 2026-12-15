using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Pages.Observability;
using CloudShell.Hosting.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace CloudShell.Abstractions.Tests;

public sealed class TelemetryLoadingTests
{
    [Fact]
    public async Task InitialFailureCanBeRetriedWithoutPublishingEmptyResults()
    {
        var fail = true;
        using var page = Create(() => fail
            ? Task.FromException<IReadOnlyList<Resource>>(new Exception("private connection"))
            : Task.FromResult<IReadOnlyList<Resource>>([]));
        await Load(page);
        Assert.False(Get<bool>(page, "HasLoaded"));
        Assert.True(Get<bool>(page, "LoadFailed"));
        fail = false;
        await Load(page);
        Assert.True(Get<bool>(page, "HasLoaded"));
        Assert.False(Get<bool>(page, "LoadFailed"));
    }

    [Fact]
    public async Task FailedRefreshRetainsPreviousSnapshotAndDoesNotOverlap()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<Resource>>();
        var calls = 0;
        using var page = Create(() => ++calls == 1
            ? Task.FromResult<IReadOnlyList<Resource>>([]) : pending.Task);
        await Load(page);
        var previous = Get<object>(page, "WorkspaceViews");
        var refresh = Load(page);
        await Load(page);
        Assert.Equal(2, calls);
        Assert.True(Get<bool>(page, "IsLoading"));
        pending.SetException(new Exception("private connection"));
        await refresh;
        Assert.Same(previous, Get<object>(page, "WorkspaceViews"));
        Assert.True(Get<bool>(page, "HasLoaded"));
        Assert.True(Get<bool>(page, "LoadFailed"));
    }

    [Fact]
    public async Task DisposedPageIgnoresPendingResponse()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<Resource>>();
        var page = Create(() => pending.Task);
        var loading = Load(page);
        page.Dispose();
        pending.SetResult([]);
        await loading;
        Assert.False(Get<bool>(page, "HasLoaded"));
    }

    private static Telemetry Create(Func<Task<IReadOnlyList<Resource>>> lookup)
    {
        var page = new Telemetry();
        Set(page, "ResourceManager", Proxy<IResourceManager>(() => lookup()));
        Set(page, "LogManager", Proxy<ILogManager>(() => Task.FromResult<IReadOnlyList<LogSource>>([])));
        Set(page, "TraceManager", Proxy<ITraceManager>(() => Task.FromResult<IReadOnlyList<TraceSpan>>([])));
        Set(page, "MetricManager", Proxy<IMetricManager>(() => Task.FromResult<IReadOnlyList<MetricPoint>>([])));
        Set(page, "Authorization", Proxy<ICloudShellAuthorizationService>(() => true));
        var services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        Set(page, "L", services.GetRequiredService<IStringLocalizer<SharedResource>>());
        return page;
    }

    private static T Proxy<T>(Func<object> result) where T : class
    {
        var proxy = DispatchProxy.Create<T, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)proxy).Handler = (_, _) => result();
        return proxy;
    }
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(object page, string name, object value) => typeof(Telemetry).GetProperty(name, Flags)!.SetValue(page, value);
    private static T Get<T>(object page, string name) => (T)typeof(Telemetry).GetProperty(name, Flags)!.GetValue(page)!;
    private static Task Load(object page) => (Task)typeof(Telemetry).GetMethod("LoadAsync", Flags)!.Invoke(page, null)!;
}
