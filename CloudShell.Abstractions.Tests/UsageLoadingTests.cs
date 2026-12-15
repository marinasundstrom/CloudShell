using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Shell;
using CloudShell.Abstractions.Usage;
using CloudShell.Hosting.ResourceManager;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using UsagePage = CloudShell.Hosting.Components.Pages.Usage.Usage;

namespace CloudShell.Abstractions.Tests;

public sealed class UsageLoadingTests
{
    [Fact]
    public async Task TrendPagesSurviveRefreshClampToAvailableDataAndResetWithFilters()
    {
        using var page = Create(() => Task.FromResult<IReadOnlyList<Resource>>([]));
        var now = DateTimeOffset.UtcNow;
        var count = 15;
        Set(page, "UsageManager", Proxy<IUsageManager>((method, _) => method?.Name == "ListUsageSamplesAsync"
            ? Task.FromResult<IReadOnlyList<UsageSample>>([])
            : Task.FromResult<IReadOnlyList<UsageStatistic>>(Enumerable.Range(1, count).Select(i =>
                new UsageStatistic("worker", $"batch.{i}", "ms", 1, i, i, i, i, i, now, now)).ToArray())));
        void Next() => typeof(UsagePage).GetMethod("MoveTrends", Flags)!.Invoke(page, [1]);
        await Load(page);
        Next();
        Next();
        Next();
        Assert.Equal(12, Get<int>(page, "TrendStart"));
        await Load(page, automatic: true);
        Assert.Equal(12, Get<int>(page, "TrendStart"));
        count = 9;
        await Load(page);
        Assert.Equal(6, Get<int>(page, "TrendStart"));
        Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "worker" }).SetParameterProperties(page);
        await Load(page);
        Assert.Equal(0, Get<int>(page, "TrendStart"));
        Next();
        Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?> { ["UsageName"] = "batch.1" }).SetParameterProperties(page);
        await Load(page);
        Assert.Equal(0, Get<int>(page, "TrendStart"));
    }

    [Fact]
    public async Task InitialFailureCanRetryWithoutClaimingEmptyData()
    {
        var fail = true;
        using var page = Create(() => fail ? Task.FromException<IReadOnlyList<Resource>>(new Exception("private details")) : Task.FromResult<IReadOnlyList<Resource>>([]));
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
        using var page = Create(() => ++calls == 1 ? Task.FromResult<IReadOnlyList<Resource>>([]) : pending.Task);
        await Load(page);
        var refreshed = Get<object>(page, "LastRefreshed");
        var loading = Load(page);
        await Load(page);
        Assert.Equal(2, calls);
        Assert.True(Get<bool>(page, "HasLoaded"));
        pending.SetException(new Exception("private details"));
        await loading;
        Assert.Equal(refreshed, Get<object>(page, "LastRefreshed"));
        Assert.True(Get<bool>(page, "LoadFailed"));
    }

    [Fact]
    public async Task FilterChangeStartsNewRequestAndIgnoresOldFailure()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<Resource>>();
        var calls = 0;
        using var page = Create(() => ++calls == 1 ? pending.Task : Task.FromResult<IReadOnlyList<Resource>>([]));
        var first = Load(page);
        page.ResourceId = "second";
        await Load(page);
        Assert.True(Get<bool>(page, "HasLoaded"));
        pending.SetException(new Exception("old request"));
        await first;
        Assert.False(Get<bool>(page, "LoadFailed"));
        Assert.True(Get<bool>(page, "HasLoaded"));
    }

    [Fact]
    public async Task DisposalRejectsPendingResults()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<Resource>>();
        var page = Create(() => pending.Task);
        var loading = Load(page);
        page.Dispose();
        pending.SetResult([]);
        await loading;
        Assert.False(Get<bool>(page, "HasLoaded"));
    }

    [Fact]
    public async Task PausedUsageSkipsParentRefreshButAllowsManualAndScopeChanges()
    {
        var calls = 0;
        using var page = Create(() => { calls++; return Task.FromResult<IReadOnlyList<Resource>>([]); });
        await Load(page);
        Set(page, "AutoRefresh", false);
        await Load(page, automatic: true);
        Assert.Equal(1, calls);
        await Load(page);
        Assert.Equal(2, calls);
        page.ResourceId = "other";
        await Load(page, automatic: true);
        Assert.Equal(3, calls);
        page.UsageName = "cpu";
        await Load(page, automatic: true);
        Assert.Equal(4, calls);
        Set(page, "AutoRefresh", true);
        await Load(page, automatic: true);
        Assert.Equal(5, calls);
    }

    private static UsagePage Create(Func<Task<IReadOnlyList<Resource>>> lookup)
    {
        var auth = Proxy<ICloudShellAuthorizationService>((_, _) => true);
        var settings = Proxy<ICloudShellUserSettingsProvider>((_, _) => Task.FromResult<CloudShellUserSetting?>(null));
        using var services = new ServiceCollection().AddOptions().BuildServiceProvider();
        var page = new UsagePage();
        Set(page, "Authorization", auth);
        Set(page, "DisplaySettings", new ResourceManagerDisplaySettings(services.GetRequiredService<IOptionsMonitor<ResourceManagerUiOptions>>(), auth, settings));
        Set(page, "ResourceManager", Proxy<IResourceManager>((_, _) => lookup()));
        Set(page, "UsageManager", Proxy<IUsageManager>((method, _) => method?.Name == "ListUsageSamplesAsync"
            ? Task.FromResult<IReadOnlyList<UsageSample>>([])
            : Task.FromResult<IReadOnlyList<UsageStatistic>>([])));
        return page;
    }
    private static T Proxy<T>(Func<MethodInfo?, object?[]?, object?> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)proxy).Handler = handler;
        return proxy;
    }
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Set(object page, string name, object value) => typeof(UsagePage).GetProperty(name, Flags)!.SetValue(page, value);
    private static T Get<T>(object page, string name) => (T)(typeof(UsagePage).GetProperty(name, Flags)?.GetValue(page) ?? typeof(UsagePage).GetField(name, Flags)!.GetValue(page))!;
    private static Task Load(object page, bool automatic = false) => (Task)typeof(UsagePage).GetMethod("LoadUsageAsync", Flags)!.Invoke(page, [automatic])!;
}
