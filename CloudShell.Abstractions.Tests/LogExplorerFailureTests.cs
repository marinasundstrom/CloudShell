using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Shell;
using CloudShell.Hosting.ResourceManager;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Logs;
using CloudShell.Hosting.Components.Pages.Logs;
using Microsoft.Extensions.Logging.Abstractions;

namespace CloudShell.Abstractions.Tests;

public sealed class LogExplorerFailureTests
{
    [Fact]
    public async Task SessionOpeningAfterNavigationIsReleasedWithoutReading()
    {
        var explorer = new LogExplorer();
        var pending = new TaskCompletionSource<ILogSession?>();
        Set(explorer, "LogManager", Proxy<ILogManager>((_, _) => new ValueTask<ILogSession?>(pending.Task)));
        var source = new LogSource("api", "API", "Test", "API", LogSourceKind.Resource);
        var load = typeof(LogExplorer).GetMethod("LoadLogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var read = (Task)load.Invoke(explorer, [source])!;
        await explorer.DisposeAsync();
        var calls = new List<string>();
        pending.SetResult(Proxy<ILogSession>((method, _) =>
        {
            calls.Add(method!.Name);
            return ValueTask.CompletedTask;
        }));
        await read;
        Assert.Equal(nameof(IAsyncDisposable.DisposeAsync), Assert.Single(calls));
    }

    [Fact]
    public async Task PendingMergedReadCannotPublishAsANewerSourceSelection()
    {
        await using var explorer = new LogExplorer { SourceIds = "api" };
        var pending = new TaskCompletionSource<ILogSession?>();
        Set(explorer, "LogManager", Proxy<ILogManager>((_, _) => new ValueTask<ILogSession?>(pending.Task)));
        var api = new LogSource("api", "API", "Test", "API", LogSourceKind.Resource);
        var worker = api with { Id = "worker", Name = "Worker" };
        var merged = api with { Id = "__all" };
        Set(explorer, "VisibleLogSources", new[] { api, worker });
        var load = typeof(LogExplorer).GetMethod("LoadLogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var matches = typeof(LogExplorer).GetMethod("IsLoadedSource", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var read = (Task)load.Invoke(explorer, [merged])!;
        explorer.SourceIds = "worker";
        pending.SetResult(null);
        await read;

        Assert.False((bool)matches.Invoke(explorer, [merged])!);
        Assert.False((bool)matches.Invoke(explorer, [worker])!);
        explorer.SourceIds = "api";
        Assert.True((bool)matches.Invoke(explorer, [merged])!);
    }

    [Fact]
    public async Task WorkspaceRefreshDoesNotOverlapOrRepeatSelectionLoading()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<LogSource>>();
        var calls = 0;
        var manager = Proxy<ILogManager>((_, _) => { calls++; return pending.Task; });
        await using var explorer = new LogExplorer { View = "sources" };
        using var services = new ServiceCollection().AddOptions().BuildServiceProvider();
        Set(explorer, "DisplaySettings", new ResourceManagerDisplaySettings(
            services.GetRequiredService<IOptionsMonitor<ResourceManagerUiOptions>>(),
            Proxy<ICloudShellAuthorizationService>((_, _) => true),
            Proxy<ICloudShellUserSettingsProvider>((_, _) => Task.FromResult<CloudShellUserSetting?>(null))));
        Set(explorer, "LogManager", manager);
        Set(explorer, "Logger", NullLogger<LogExplorer>.Instance);
        var load = typeof(LogExplorer).GetMethod("LoadParametersAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var first = (Task)load.Invoke(explorer, null)!;
        var second = (Task)load.Invoke(explorer, null)!;
        Assert.Equal(1, calls);
        pending.SetResult([]);
        await Task.WhenAll(first, second);
        await (Task)load.Invoke(explorer, null)!;
        Assert.Equal(1, calls);

        explorer.LogSourceId = "another-source";
        await (Task)load.Invoke(explorer, null)!;
        Assert.Equal(2, calls);
    }

    private static T Proxy<T>(Func<MethodInfo?, object?[]?, object?> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)proxy).Handler = handler;
        return proxy;
    }

    [Theory]
    [InlineData("app:frontend")]
    [InlineData("replica:one")]
    public void SelectingSourcePreservesOwnerOrReplicaFilter(string resourceId)
    {
        var explorer = new LogExplorer { ResourceId = resourceId, View = "sources" };
        Set(explorer, "LogResourceFilters", new[]
        {
            new CloudShell.Hosting.Components.ResourceManager.ResourceSourceSelectOption(resourceId, "Resource")
        });
        var source = new LogSource("replica-logs", "Console", "Provider", "Replica", LogSourceKind.Resource,
            ResourceId: "app:frontend", ProducerResourceId: "replica:one");
        var route = (string)typeof(LogExplorer).GetMethod("BuildLogSourceRoute", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(explorer, [source, "trace-1"])!;
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri("http://workspace" + route).Query);

        Assert.Equal(resourceId, query["resourceId"].ToString());
        Assert.Equal("replica-logs", query["logSourceId"].ToString());
        Assert.Equal("trace-1", query["traceId"].ToString());
        Assert.False(query.ContainsKey("view"));
    }

    [Fact]
    public async Task StartingUnavailableStreamReportsRecoverableError()
    {
        var explorer = new LogExplorer();
        Set(explorer, "LogManager", new UnavailableLogManager());
        Set(explorer, "Logger", NullLogger<LogExplorer>.Instance);
        var source = new LogSource("console", "Console", "Provider", "App", LogSourceKind.Resource,
            Capabilities: LogSourceCapabilities.Read | LogSourceCapabilities.Stream);

        var start = typeof(LogExplorer).GetMethod("StartStreamingAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)start.Invoke(explorer, [source])!;

        var error = (string?)Get(explorer, "ReadError");
        Assert.Contains("Control Plane", error);
        Assert.DoesNotContain("private provider detail", error);
        Assert.Equal(false, Get(explorer, "IsStreaming"));
        await explorer.DisposeAsync();
    }

    [Fact]
    public async Task DiscoveryFailureCanRetryWithoutBreakingTheExplorer()
    {
        var manager = new UnavailableLogManager { FailDiscovery = true };
        await using var explorer = new LogExplorer { Inline = true };
        Set(explorer, "LogManager", manager);
        Set(explorer, "Logger", NullLogger<LogExplorer>.Instance);
        Assert.False(await Discover(explorer));
        Assert.Equal(true, Get(explorer, "SourceLoadFailed"));
        Assert.Equal(false, Get(explorer, "IsLoadingSources"));

        manager.FailDiscovery = false;
        Assert.True(await Discover(explorer));
        Assert.Equal(false, Get(explorer, "SourceLoadFailed"));
    }

    [Fact]
    public async Task InitialParametersDoNotFetchBeforeFirstRender()
    {
        var manager = new UnavailableLogManager();
        await using var explorer = new LogExplorer { Inline = true };
        Set(explorer, "LogManager", manager);
        var parameters = typeof(LogExplorer).GetMethod("OnParametersSetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)parameters.Invoke(explorer, null)!;
        Assert.Equal(0, manager.DiscoveryCalls);
    }

    private static Task<bool> Discover(LogExplorer explorer) =>
        (Task<bool>)typeof(LogExplorer).GetMethod("TryLoadVisibleLogsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(explorer, null)!;

    private static void Set(object target, string name, object value) =>
        typeof(LogExplorer).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static object? Get(object target, string name) =>
        typeof(LogExplorer).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);

    private sealed class UnavailableLogManager : ILogManager
    {
        public bool FailDiscovery { get; set; }
        public int DiscoveryCalls { get; private set; }
        public Task<IReadOnlyList<LogSource>> ListLogSourcesAsync(LogQuery? query = null, CancellationToken cancellationToken = default)
        {
            DiscoveryCalls++;
            return FailDiscovery
                ? Task.FromException<IReadOnlyList<LogSource>>(new HttpRequestException("private provider detail"))
                : Task.FromResult<IReadOnlyList<LogSource>>([]);
        }
        public Task<LogSource?> GetLogSourceAsync(string logSourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<LogSource?>(null);
        public ValueTask<ILogSession?> OpenLogSessionAsync(LogSessionOptions options, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<ILogSession?>(new HttpRequestException("private provider detail"));
    }
}
