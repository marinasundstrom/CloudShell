using System.Reflection;
using CloudShell.EventBroker.Client;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI.EventBroker.Pages;
using CloudShell.Abstractions.Authorization;
using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class EventBrokerStreamLoadingTests
{
    [Theory]
    [InlineData(System.Net.HttpStatusCode.Forbidden)]
    [InlineData(System.Net.HttpStatusCode.Unauthorized)]
    public async Task DeniedRefreshClearsPreviouslyVisibleStreams(System.Net.HttpStatusCode status)
    {
        ManagerProxy proxy = null!;
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedStreams>(Parameters());
            proxy.Component!.SeedSnapshot();
            Assert.Contains("orders", rendered.ToHtmlString());
            proxy.Lookup = () => Task.FromException<Resource?>(new HttpRequestException("private details", null, status));
            await proxy.Component.SetParametersAsync(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("read permissions", html);
            Assert.DoesNotContain("private details", html);
            Assert.DoesNotContain("orders", html);
            Assert.DoesNotContain("previously loaded", html);
        }, () => Task.FromResult<Resource?>(Broker("events:broker")), capture => proxy = capture);
    }

    [Fact]
    public async Task StreamSearchAndSortingApplyAcrossAllPages()
    {
        ManagerProxy proxy = null!;
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedStreams>(Parameters());
            var component = proxy.Component!;
            var now = DateTimeOffset.UtcNow;
            component.SeedSnapshot(Enumerable.Range(1, 7).Select(i =>
                new EventBrokerStreamSummary($"line-{i}", 10 - i, i, i == 1 ? null : now.AddMinutes(i))));
            Assert.Contains("Next streams", rendered.ToHtmlString());
            Assert.Contains("line-7", rendered.ToHtmlString());
            Assert.DoesNotContain("line-1", rendered.ToHtmlString());
            component.Change("Sort", "events");
            Assert.Contains("line-1", rendered.ToHtmlString());
            Assert.DoesNotContain("line-7", rendered.ToHtmlString());
            component.Change("Search", " LINE-7 ");
            Assert.Contains("1 of 7 streams", rendered.ToHtmlString());
            Assert.Contains("line-7", rendered.ToHtmlString());
            Assert.DoesNotContain("Next streams", rendered.ToHtmlString());
            component.Change("Search", "missing");
            Assert.Contains("No matching streams", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(Broker("events:broker")), capture => proxy = capture);
    }

    [Fact]
    public async Task WidgetTotalsUseAllStreamsAndOnlyShowTheLatestName()
    {
        ManagerProxy proxy = null!;
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedStreams>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["ResourceId"] = "events:broker", ["SummaryOnly"] = true }));
            proxy.Component!.SeedSnapshot([new("earlier", 50, 93, null), new("latest-orders", 71, 213, DateTimeOffset.UtcNow)]);
            var html = rendered.ToHtmlString();
            Assert.Contains("Retained events", html);
            Assert.Contains("121", html);
            Assert.Contains("latest-orders", html);
            Assert.Contains("/streams?stream=latest-orders", html);
            Assert.Contains("/streams?order=events", html);
            Assert.DoesNotContain("earlier", html);
            Assert.DoesNotContain("<table", html);
        }, () => Task.FromResult<Resource?>(Broker("events:broker")), capture => proxy = capture);
    }

    [Fact]
    public async Task WidgetEncodesTheSelectedStreamAndKeepsSingleStreamTotalsPlain()
    {
        ManagerProxy proxy = null!;
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedStreams>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["ResourceId"] = "events:broker", ["SummaryOnly"] = true }));
            proxy.Component!.SeedSnapshot([new("orders/A+B & #1", 5, 6, DateTimeOffset.UtcNow)]);
            var html = rendered.ToHtmlString();
            Assert.Contains("/streams?stream=orders%2FA%2BB%20%26%20%231", html);
            Assert.DoesNotContain("order=events", html);
        }, () => Task.FromResult<Resource?>(Broker("events:broker")), capture => proxy = capture);
    }

    [Fact]
    public async Task StreamLinkIsExactUntilEditedAndMissingTimeDoesNotImplyEmpty()
    {
        ManagerProxy proxy = null!;
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedStreams>(Parameters());
            var component = proxy.Component!;
            component.Change("StreamQuery", "orders");
            await component.SetParametersAsync(Parameters());
            component.SeedSnapshot([new("orders", 5, 6, null), new("orders-archive", 0, 0, null)]);
            var html = rendered.ToHtmlString();
            Assert.Contains("1 of 2 streams", html);
            Assert.Contains("Not reported", html);
            Assert.DoesNotContain("No events", html);
            Assert.DoesNotContain("orders-archive", html);

            component.Change("Search", "order");
            Assert.Contains("orders-archive", rendered.ToHtmlString());
            Assert.Contains("No events", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(Broker("events:broker")), capture => proxy = capture);
    }

    [Fact]
    public async Task PendingLookupDoesNotClaimResourceIsUnavailable()
    {
        var pending = new TaskCompletionSource<Resource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Render(async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<EventBrokerStreams>(Parameters());
            Assert.Contains("Loading streams", rendered.ToHtmlString());
            Assert.DoesNotContain("unavailable", rendered.ToHtmlString());
            pending.SetResult(null);
            await rendered.QuiescenceTask;
            Assert.Contains("Event Broker is unavailable", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task FailedLookupOffersRetryWithoutExposingExceptionDetails()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<EventBrokerStreams>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Unable to load streams", html);
            Assert.Contains("Retry", html);
            Assert.DoesNotContain("No retained events", html);
            Assert.DoesNotContain("private provider diagnostics", html);
        }, () => Task.FromException<Resource?>(new InvalidOperationException("private provider diagnostics")));
    }

    [Fact]
    public async Task LateLookupCannotReplaceNewResourceSelection()
    {
        var pending = new TaskCompletionSource<Resource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        var proxy = (ManagerProxy)(object)manager;
        proxy.Lookup = () => pending.Task;
        var component = new EventBrokerStreams();
        var type = typeof(EventBrokerStreams);
        PropertyInfo Property(string name) => type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        Property("ResourceManager").SetValue(component, manager);
        Property("ResourceId").SetValue(component, "events:first");
        Task Load() => (Task)type.GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, null)!;
        var firstLoad = Load();
        var second = Broker("events:second");
        Property("ResourceId").SetValue(component, second.Id);
        proxy.Lookup = () => Task.FromResult<Resource?>(second);
        await Load();
        pending.SetResult(Broker("events:first"));
        await firstLoad;
        Assert.Same(second, Property("Resource").GetValue(component));
    }

    [Fact]
    public async Task PopulatedRefreshKeepsSummaryAndRowsAndDoesNotRestartPendingLoad()
    {
        ManagerProxy proxy = null!;
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedStreams>(Parameters());
            // Supply a previously observed stream snapshot without an external broker.
            var component = proxy.Component!;
            component.SeedSnapshot();
            var pending = new TaskCompletionSource<Resource?>();
            var reads = 0;
            proxy.Lookup = () => { reads++; return pending.Task; };
            var refresh = component.SetParametersAsync(Parameters());
            var during = rendered.ToHtmlString();
            Assert.Contains("1 retained stream", during);
            Assert.Contains("orders", during);
            Assert.Contains("Refreshing Streams", during);
            Assert.Contains("Refreshing Protocols", during);
            Assert.Contains("aria-busy=\"true\"", during);
            await component.SetParametersAsync(Parameters());
            Assert.Equal(1, reads);
            pending.SetException(new Exception("private provider diagnostics"));
            await refresh;
            var failed = rendered.ToHtmlString();
            Assert.Contains("Showing previously loaded streams", failed);
            Assert.Contains("orders", failed);
            Assert.Contains("1 retained stream", failed);
            Assert.DoesNotContain("private provider diagnostics", failed);
            Assert.DoesNotContain("aria-busy=\"true\"", failed);
        }, () => Task.FromResult<Resource?>(Broker("events:broker")), capture => proxy = capture);
    }

    [Fact]
    public async Task DisposedPanelIgnoresPendingLookup()
    {
        ManagerProxy proxy = null!;
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedStreams>(Parameters());
            proxy.Component!.Dispose();
            pending.SetResult(Broker("events:broker"));
            await rendered.QuiescenceTask;
            Assert.Null(typeof(EventBrokerStreams).GetProperty("Resource", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(proxy.Component));
        }, () => pending.Task, capture => proxy = capture);
    }

    public sealed class CapturedStreams : EventBrokerStreams
    {
        [Inject] public ManagerProxy Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public void Change(string property, string value)
        {
            typeof(EventBrokerStreams).GetProperty(property, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(this, value);
            StateHasChanged();
        }
        public void SeedSnapshot(IEnumerable<EventBrokerStreamSummary>? rows = null)
        {
            var streams = (List<EventBrokerStreamSummary>)typeof(EventBrokerStreams).GetProperty("Streams", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(this)!;
            streams.AddRange(rows ?? [new("orders", 42, 42, DateTimeOffset.UtcNow)]);
            typeof(EventBrokerStreams).GetProperty("Error", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(this, null);
            StateHasChanged();
        }
    }

    private static Resource Broker(string id) => new(id, id, "Event Broker", "test", "local",
        ResourceState.Running, [], "1", DateTimeOffset.UtcNow, []);

    private static ParameterView Parameters() => ParameterView.FromDictionary(
        new Dictionary<string, object?> { ["ResourceId"] = "events:broker" });

    private static async Task Render(Func<HtmlRenderer, Task> test, Func<Task<Resource?>> lookup, Action<ManagerProxy>? configure = null)
    {
        var manager = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        var proxy = (ManagerProxy)(object)manager;
        proxy.Lookup = lookup;
        configure?.Invoke(proxy);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJsRuntime>();
        services.AddSingleton(manager);
        services.AddSingleton(proxy);
        services.AddSingleton<ICloudShellAuthorizationService, AllowAccess>();
        services.Configure<CloudShellAuthenticationOptions>(options => options.Enabled = false);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }

    public class ManagerProxy : DispatchProxy
    {
        public CapturedStreams? Component;
        public Func<Task<Resource?>> Lookup { get; set; } = null!;
        public IReadOnlyList<Resource> Children { get; set; } = [];
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => Lookup(),
            "ListResourceChildrenAsync" => Task.FromResult(Children),
            "ListResourcesAsync" => Task.FromResult<IReadOnlyList<Resource>>([]),
            _ => throw new NotSupportedException(method?.Name)
        };
    }

    private sealed class AllowAccess : ICloudShellAuthorizationService
    {
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) => true;
        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => true;
        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) => true;
    }

    private sealed class PrerenderJsRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("No JavaScript during prerender.");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
