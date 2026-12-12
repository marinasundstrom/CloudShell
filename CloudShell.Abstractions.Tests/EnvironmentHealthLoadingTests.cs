using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Pages.Resources;

namespace CloudShell.Abstractions.Tests;

public sealed class EnvironmentHealthLoadingTests
{
    [Fact]
    public async Task SearchIncludesChecksOutsideTheCurrentPageAndResetsPaging()
    {
        var resources = Enumerable.Range(1, 21).Select(index => Resource() with
        {
            Id = $"resource-{index:00}", Name = $"Worker {index:00}",
            HealthChecks = [new("/health", Name: $"Check {index:00}")]
        }).ToArray();
        using var page = Create(() => Task.FromResult<IReadOnlyList<Resource>>(resources));
        await Load(page);
        var position = typeof(Health).GetField("Page", Flags)!;
        position.SetValue(page, 2);
        typeof(Health).GetProperty("Search", Flags)!.SetValue(page, "  check 04 ");
        Assert.Equal(0, position.GetValue(page));
        Assert.Equal("resource-04", Assert.Single((IEnumerable<Resource>)Get(page, "VisibleResources")!).Id);

        position.SetValue(page, 1);
        typeof(Health).GetProperty("StatusFilter", Flags)!.SetValue(page, "healthy");
        Assert.Equal(0, position.GetValue(page));
        Assert.Empty((IEnumerable<Resource>)Get(page, "VisibleResources")!);
        typeof(Health).GetProperty("StatusFilter", Flags)!.SetValue(page, "pending");
        Assert.Single((IEnumerable<Resource>)Get(page, "VisibleResources")!);
    }

    [Fact]
    public async Task InitialFailureIsNotAnEmptyInventoryAndRetryRecovers()
    {
        var fail = true;
        using var page = Create(() => fail
            ? Task.FromException<IReadOnlyList<Resource>>(new Exception("private connection"))
            : Task.FromResult<IReadOnlyList<Resource>>([]));
        await Load(page);
        Assert.False((bool)Get(page, "HasLoaded")!);
        Assert.True((bool)Get(page, "LoadFailed")!);
        fail = false;
        await Load(page);
        Assert.True((bool)Get(page, "HasLoaded")!);
        Assert.False((bool)Get(page, "LoadFailed")!);
    }

    [Fact]
    public async Task PendingRefreshRetainsInventoryAndDoesNotOverlapAnotherRefresh()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<Resource>>();
        var calls = 0;
        using var page = Create(() => ++calls == 1
            ? Task.FromResult<IReadOnlyList<Resource>>([Resource()]) : pending.Task);
        await Load(page);
        var previous = Get(page, "Resources");
        var refresh = Load(page);
        await Load(page);
        Assert.Equal(2, calls);
        Assert.Same(previous, Get(page, "Resources"));
        pending.SetException(new Exception("private connection"));
        await refresh;
        Assert.Same(previous, Get(page, "Resources"));
        Assert.True((bool)Get(page, "LoadFailed")!);
    }

    [Fact]
    public async Task FailedHealthLookupDoesNotPublishPartiallyUpdatedInventory()
    {
        var fail = false;
        using var page = Create(() => Task.FromResult<IReadOnlyList<Resource>>(fail ? [] : [Resource()]), () => fail);
        await Load(page);
        var previous = Get(page, "Resources");
        fail = true;
        await Load(page);
        Assert.Same(previous, Get(page, "Resources"));
        Assert.True((bool)Get(page, "LoadFailed")!);
    }

    [Fact]
    public async Task DisposedPageIgnoresPendingResponse()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<Resource>>();
        var page = Create(() => pending.Task);
        var load = Load(page);
        page.Dispose();
        pending.SetResult([Resource()]);
        await load;
        Assert.False((bool)Get(page, "HasLoaded")!);
    }

    private static Health Create(Func<Task<IReadOnlyList<Resource>>> lookup, Func<bool>? failHealth = null)
    {
        var resources = DispatchProxy.Create<IResourceManager, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)resources).Handler = (_, _) => lookup();
        var health = DispatchProxy.Create<IResourceHealthManager, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)health).Handler = (_, _) =>
            failHealth?.Invoke() == true
                ? Task.FromException<IReadOnlyDictionary<string, ResourceHealthSummary>>(new Exception("private connection"))
                : Task.FromResult<IReadOnlyDictionary<string, ResourceHealthSummary>>(new Dictionary<string, ResourceHealthSummary>());
        var page = new Health();
        typeof(Health).GetProperty("ResourceManager", Flags)!.SetValue(page, resources);
        typeof(Health).GetProperty("HealthChecks", Flags)!.SetValue(page, health);
        return page;
    }

    private static Resource Resource() => new("test", "Test", "test", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, []);
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object? Get(object page, string name) => typeof(Health).GetProperty(name, Flags)?.GetValue(page) ?? typeof(Health).GetField(name, Flags)?.GetValue(page);
    private static Task Load(object page) => (Task)typeof(Health).GetMethod("OnInitializedAsync", Flags)!.Invoke(page, null)!;
}
