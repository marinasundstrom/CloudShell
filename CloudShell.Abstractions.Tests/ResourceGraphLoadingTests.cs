using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Shell;
using CloudShell.Abstractions.Observability;
using CloudShell.Hosting.ResourceManager;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using GraphPage = CloudShell.Hosting.Components.Pages.Resources.ResourceDependencyGraph;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceGraphLoadingTests
{
    [Fact]
    public async Task InitialLifecycleDoesNotLoadBeforeRendering()
    {
        var reads = 0;
        await using var page = Create(() => { reads++; return Task.FromResult<IReadOnlyList<Resource>>([]); });
        typeof(GraphPage).GetMethod("OnInitialized", Flags)!.Invoke(page, null);
        Assert.Equal(0, reads);
        Assert.False(Get<bool>(page, "HasLoaded"));
    }

    [Fact]
    public async Task InitialFailureCanRetryWithoutClaimingEmptyData()
    {
        var fail = true;
        await using var page = Create(() => fail ? Task.FromException<IReadOnlyList<Resource>>(new Exception("private details")) : Task.FromResult<IReadOnlyList<Resource>>([]));
        await Load(page);
        Assert.False(Get<bool>(page, "HasLoaded"));
        Assert.True(Get<bool>(page, "LoadFailed"));
        fail = false;
        await Load(page);
        Assert.True(Get<bool>(page, "HasLoaded"));
        Assert.False(Get<bool>(page, "LoadFailed"));
    }

    [Fact]
    public async Task FailedRefreshRetainsPreviousSnapshot()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<Resource>>();
        var calls = 0;
        await using var page = Create(() => ++calls == 1 ? Task.FromResult<IReadOnlyList<Resource>>([]) : pending.Task);
        await Load(page);
        var refreshed = Get<object>(page, "Graph");
        var loading = Load(page);
        await Load(page);
        Assert.Equal(2, calls);
        Assert.True(Get<bool>(page, "HasLoaded"));
        pending.SetException(new Exception("private details"));
        await loading;
        Assert.Equal(refreshed, Get<object>(page, "Graph"));
        Assert.True(Get<bool>(page, "LoadFailed"));
    }

    [Fact]
    public async Task DisposalRejectsPendingResults()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<Resource>>();
        var page = Create(() => pending.Task);
        var loading = Load(page);
        await page.DisposeAsync();
        pending.SetResult([]);
        await loading;
        Assert.False(Get<bool>(page, "HasLoaded"));
    }

    private static GraphPage Create(Func<Task<IReadOnlyList<Resource>>> lookup)
    {
        var auth = Proxy<ICloudShellAuthorizationService>((_, _) => true);
        var settings = Proxy<ICloudShellUserSettingsProvider>((_, _) => Task.FromResult<CloudShellUserSetting?>(null));
        using var services = new ServiceCollection().AddOptions().BuildServiceProvider();
        var page = new GraphPage();
        Set(page, "DisplaySettings", new ResourceManagerDisplaySettings(services.GetRequiredService<IOptionsMonitor<ResourceManagerUiOptions>>(), auth, settings));
        Set(page, "ResourceManager", Proxy<IResourceManager>((method, _) => method?.Name == "ListResourcesAsync" ? lookup() : null));
        return page;
    }
    private static T Proxy<T>(Func<MethodInfo?, object?[]?, object?> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)proxy).Handler = handler;
        return proxy;
    }
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(object page, string name, object value) => typeof(GraphPage).GetProperty(name, Flags)!.SetValue(page, value);
    private static T Get<T>(object page, string name) => (T)(typeof(GraphPage).GetProperty(name, Flags)?.GetValue(page) ?? typeof(GraphPage).GetField(name, Flags)!.GetValue(page))!;
    private static Task Load(object page) => (Task)typeof(GraphPage).GetMethod("LoadGraphAsync", Flags)!.Invoke(page, null)!;
}
