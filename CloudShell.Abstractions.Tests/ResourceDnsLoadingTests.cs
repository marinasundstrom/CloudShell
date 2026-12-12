using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Shell;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Pages.Resources;
using CloudShell.Hosting.ResourceManager;
using CoreShell;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceDnsLoadingTests
{
    [Fact]
    public async Task InitialFailureStaysLocalAndCanBeRetried()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDns>(Parameters());
            Assert.Contains("Loading DNS mappings", rendered.ToHtmlString());
            Assert.DoesNotContain("Resource not found", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await rendered.QuiescenceTask;
            Assert.Contains("DNS mappings could not be loaded", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters());
            Assert.Contains("Owned DNS names", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task RefreshFailureKeepsSnapshotAndCoalescesPendingReads()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDns>(Parameters());
            Assert.Contains("Owned DNS names", rendered.ToHtmlString());
            var pending = new TaskCompletionSource();
            state.Read = () => pending.Task;
            var refresh = state.Component!.SetParametersAsync(Parameters());
            await state.Component.SetParametersAsync(Parameters());
            Assert.Equal(2, state.Reads);
            Assert.Contains("Refreshing DNS mappings", rendered.ToHtmlString());
            Assert.Contains("Owned DNS names", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await refresh;
            Assert.Contains("Owned DNS names", rendered.ToHtmlString());
            Assert.Contains("could not be loaded", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task OldResponseCannotReplaceNewResourceSnapshot()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDns>(Parameters());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters("other"));
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Equal("other", ((Resource)state.Component.GetResource()!).Id);
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task FailedMappingsReadDoesNotPublishPartialResourceSnapshot()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedDns>(Parameters());
            var original = state.Component!.GetResource();
            state.FailMappings = true;
            await state.Component.SetParametersAsync(Parameters());
            Assert.Same(original, state.Component.GetResource());
        });
    }

    [Fact]
    public async Task DisposalIgnoresPendingResponse()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDns>(Parameters());
            state.Component!.Dispose();
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Null(state.Component.GetResource());
        });
    }

    [Fact]
    public async Task EditingIsDisabledDuringRefreshAndAfterFailure()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedDns>(Parameters());
            Assert.True(state.Component!.CanAdd());
            var pending = new TaskCompletionSource();
            state.Read = () => pending.Task;
            var refresh = state.Component.SetParametersAsync(Parameters());
            Assert.False(state.Component.CanAdd());
            pending.SetException(new Exception("private details"));
            await refresh;
            Assert.False(state.Component.CanAdd());
            state.Read = () => Task.CompletedTask;
            await state.Component.Refresh();
            Assert.True(state.Component.CanAdd());
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PopulatedMappingsStayIntactWhenRelatedResourceRefreshFails(bool isZone)
    {
        var state = new Capture { IsZone = isZone, Populated = true };
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDns>(Parameters());
            Assert.Contains("app.example.test", rendered.ToHtmlString());
            Assert.DoesNotContain("No name mappings", rendered.ToHtmlString());
            Assert.Equal(2, state.Reads); // Current resource plus the associated target or zone.
            var original = state.Component!.GetResource();
            state.FailRelated = true;
            await state.Component.Refresh();
            Assert.Same(original, state.Component.GetResource());
            Assert.Contains("app.example.test", rendered.ToHtmlString());
            Assert.Contains("DNS mappings could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task MissingResourceShowsNotFoundWithoutLoadingError()
    {
        var state = new Capture { Missing = true };
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDns>(Parameters());
            Assert.Contains("Resource not found", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task ZoneInventoryScopesAndPagesMappingsWithBothConflictAndPublicationState()
    {
        var state = new Capture();
        var zone = (await state.Get("store"))!;
        var mappings = Enumerable.Range(1, 7).Select(i => state.Mapping with
        {
            Id = $"mapping-{i}",
            Attributes = new Dictionary<string, string>
            {
                [ResourceAttributeNames.NameMappingHostName] = $"api-{i}.example.test",
                [ResourceAttributeNames.NameMappingTargetResourceId] = "target",
                [ResourceAttributeNames.NameMappingStatus] = i == 1 ? "Conflict" : "Ready",
                [ResourceAttributeNames.NameMappingMaterializationStatus] = "PublishFailed"
            }
        });
        state.Inventory = [zone, state.Mapping with { ParentResourceId = "other" }, .. mappings];
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<DnsZoneOverview>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("api-5.example.test", html);
            Assert.DoesNotContain("api-6.example.test", html);
            Assert.DoesNotContain("app.example.test", html);
            Assert.Contains("Next mappings", html);
            Assert.Contains("Conflicts: 1", html);
            Assert.Contains("Conflict ", html);
            Assert.Contains("publish failed", html);
            Assert.DoesNotContain("href=\"https://", html);
        });
    }

    [Fact]
    public async Task ZoneInventoryOffersRetryWhenTheInventoryFails()
    {
        await Render(new Capture { FailMappings = true }, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<DnsZoneOverview>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Retry", html);
            Assert.DoesNotContain("private details", html);
            Assert.DoesNotContain("No name mappings", html);
        });
    }

    [Fact]
    public async Task EndpointPanelSharesNetworkReadAndKeepsOnlyMatchingInboundAddresses()
    {
        var app = new Resource("store", "Store", "Service", "test", "local", ResourceState.Stopped,
            [new("http", "http", TargetPort: 80)], "1", DateTimeOffset.UtcNow, [],
            Attributes: new Dictionary<string, string> { [ResourceAttributeNames.VolumeMountMaterializationStatus] = "partial" });
        var network = new Resource("net", "Network", "Network", "test", "local", null,
            [new("web", "http", TargetPort: 8080)], "1", DateTimeOffset.UtcNow, [],
            ResourceClass: ResourceClass.Network,
            EndpointMappings: [new("map", "Web", new("net", "web"), new("store", "http"))],
            EndpointNetworkMappings:
            [
                new("map", "Web", new("store", "http"), "https://store.example.test", SourceEndpointName: "web"),
                new("other", "Other", new("other", "web"), "https://other.example.test", SourceEndpointName: "another")
            ]);
        var state = new Capture { Selected = app, Inventory = [network] };
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<GeneratedResourceEndpoints>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("https://store.example.test", html);
            Assert.DoesNotContain("https://other.example.test", html);
            Assert.DoesNotContain("Storage mounts not fully active", html);
            Assert.Equal(1, state.NetworkReads);
            Assert.Equal(1, state.Reads);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EndpointPanelPagesRoutesFromBothSidesOfTheConnection(bool inbound)
    {
        var app = new Resource("store", "Store", "Service", "test", "local", ResourceState.Stopped,
            [], "1", DateTimeOffset.UtcNow, []);
        var gateway = new Resource("gateway", "Gateway", "Network", "test", "local", null,
            [], "1", DateTimeOffset.UtcNow, [], ResourceClass: ResourceClass.Network,
            LoadBalancerRoutes: Enumerable.Range(0, 7).Select(i => new LoadBalancerRoute(
                $"route-{i}", $"Public route {i}", i == 0 ? LoadBalancerRouteKind.Tcp : LoadBalancerRouteKind.Http,
                $"entry-{i}", i == 0 ? new(Port: 9000) : new(Host: "shop.example.test", PathPrefix: $"/api/{i}"),
                i == 0 ? new("store", Port: 8000) : new("store", "web"))).ToArray());
        var state = new Capture { Selected = inbound ? app : gateway, Inventory = [gateway] };
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<GeneratedResourceEndpoints>(Parameters(state.Selected.Id));
            var html = rendered.ToHtmlString();
            Assert.Contains(inbound ? "Load balancer exposure" : "Load balancer routes", html);
            if (!inbound) Assert.Contains("7 total (6 HTTP, 1 TCP)", html);
            Assert.Contains("Filter routes", html);
            Assert.Contains("Next routes", html);
            // Diagnostics may mention routes outside the current page.
            var rows = html.Split("<tbody", StringSplitOptions.None)[1].Split("</tbody>", StringSplitOptions.None)[0];
            Assert.Contains("Public route 0", rows);
            Assert.Contains("entry-0", rows);
            Assert.Contains("TCP 9000", rows);
            Assert.Contains("Port 8000", rows);
            Assert.Contains("shop.example.test/api/4", rows);
            Assert.DoesNotContain("Public route 5", rows);
            Assert.Contains("fluent-anchor", rows);
            Assert.Equal(1, state.NetworkReads);
        });
    }

    [Theory]
    [InlineData(null, null, "12 total")]
    [InlineData("8", "4", "12 total (8 HTTP, 4 TCP)")]
    [InlineData("0", "0", "12 total")]
    public async Task RouteSummaryOnlyShowsKnownBreakdownsForPartialInventories(string? http, string? tcp, string expected)
    {
        var attributes = new Dictionary<string, string> { [ResourceAttributeNames.LoadBalancerRouteCount] = "12" };
        if (http is not null) attributes[ResourceAttributeNames.LoadBalancerHttpRouteCount] = http;
        if (tcp is not null) attributes[ResourceAttributeNames.LoadBalancerTcpRouteCount] = tcp;
        var gateway = new Resource("gateway", "Gateway", "Network", "test", "local", null,
            [], "1", DateTimeOffset.UtcNow, [], ResourceClass: ResourceClass.Network, Attributes: attributes,
            Capabilities: [new(ResourceCapabilityIds.NetworkingLoadBalancer)]);
        await Render(new Capture { Selected = gateway }, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<GeneratedResourceEndpoints>(Parameters(gateway.Id));
            Assert.Contains($">{expected}</dd>", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task DiagnosticsPrioritizeErrorsAndGroupRepeatedWarningsWithinThePage()
    {
        ResourceDiagnosticView[] items =
        [
            new("Info", "Startup", "Starting"),
            new("Warning", "Missing endpoint", "Route one"),
            new("Warning", "Missing endpoint", "Route two"),
            new("Warning", "Missing endpoint", "Route three"),
            new("Warning", "Missing endpoint", "Route four"),
            new("Error", "Gateway unavailable", "Check the gateway")
        ];
        await Render(new Capture(), async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CloudShell.Hosting.Components.ResourceManager.ResourceDiagnosticList>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Diagnostics"] = items }));
            var html = rendered.ToHtmlString();
            Assert.Contains("Filter diagnostics", html);
            Assert.Contains("Next diagnostics", html);
            Assert.Contains("Gateway unavailable", html);
            Assert.Contains("Missing endpoint", html);
            Assert.True(html.IndexOf("Gateway unavailable", StringComparison.Ordinal) < html.IndexOf("Missing endpoint", StringComparison.Ordinal));
            Assert.Equal(html.IndexOf("Missing endpoint", StringComparison.Ordinal), html.LastIndexOf("Missing endpoint", StringComparison.Ordinal));
            Assert.Contains("Route one", html);
            Assert.Contains("Route four", html);
            Assert.DoesNotContain("Starting", html);
        });
    }

    [Fact]
    public async Task EndpointsShowProgressAndOfferRetryWhenNetworkLookupFails()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task, FailMappings = true };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<GeneratedResourceEndpoints>(Parameters());
            Assert.Contains("Loading endpoints", rendered.ToHtmlString());
            Assert.DoesNotContain("Resource not found", rendered.ToHtmlString());
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
        });
    }

    private static ParameterView Parameters(string id = "store") => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = id });
    private static async Task Render(Capture state, Func<HtmlRenderer, Task> test)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.AddOptions();
        services.AddSingleton<NavigationManager, TestNavigation>();
        services.AddSingleton<ICloudShellAuthorizationService>(DispatchProxy.Create<ICloudShellAuthorizationService, AuthorizationProxy>());
        services.AddSingleton<ICloudShellUserSettingsProvider>(DispatchProxy.Create<ICloudShellUserSettingsProvider, UserSettingsProxy>());
        services.AddSingleton<ResourceManagerDisplaySettings>();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(state);
        var manager = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        ((ManagerProxy)(object)manager).State = state;
        services.AddSingleton(manager);
        services.AddSingleton(DispatchProxy.Create<ICoreShellRouteService, UnusedRoutes>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }
    public sealed class CapturedDns : GeneratedResourceDns
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public bool CanAdd() => (bool)typeof(GeneratedResourceDns).GetProperty("CanAddNameMapping", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(this)!;
        public Task Refresh() => (Task)typeof(GeneratedResourceDns).GetMethod("LoadAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(this, null)!;
        public object? GetResource() => typeof(GeneratedResourceDns).GetProperty("Resource", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(this);
    }
    public sealed class Capture
    {
        public CapturedDns? Component;
        public Func<Task> Read = () => Task.CompletedTask;
        public int Reads;
        public int NetworkReads;
        public Resource? Selected;
        public bool FailMappings;
        public IReadOnlyList<Resource>? Inventory;
        public bool IsZone = true;
        public bool Populated;
        public bool FailRelated;
        public bool Missing;
        public Resource Mapping => new("mapping", "app", "Name mapping", "test", "local", null, [], "1", DateTimeOffset.UtcNow, [],
            TypeId: "cloudshell.nameMapping", ParentResourceId: IsZone ? "store" : "zone",
            Attributes: new Dictionary<string, string>
            {
                [ResourceAttributeNames.NameMappingHostName] = "app.example.test",
                [ResourceAttributeNames.NameMappingTargetResourceId] = IsZone ? "target" : "store"
            });
        public async Task<Resource?> Get(string id)
        {
            Reads++;
            await Read();
            if (Missing) return null;
            if (Selected?.Id == id) return Selected;
            if (FailRelated && id == (IsZone ? "target" : "zone")) throw new Exception("private details");
            if (id == "mapping") return Mapping;
            return new Resource(id, id, "DNS Zone", "test", "local", ResourceState.Stopped, [], "1", DateTimeOffset.UtcNow, [], TypeId: IsZone ? "cloudshell.dnsZone" : "test.app");
        }
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture State = null!;
        private Task<IReadOnlyList<Resource>> Networks()
        {
            State.NetworkReads++;
            return State.FailMappings ? Task.FromException<IReadOnlyList<Resource>>(new Exception("private details"))
                : Task.FromResult<IReadOnlyList<Resource>>(State.Inventory ?? []);
        }
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => State.Get((string)args![0]!),
            "ListResourcesAsync" when args![0] is ResourceQuery { ResourceClass: ResourceClass.Network } => Networks(),
            "ListResourceChildrenAsync" or "ListResourcesAsync" => State.FailMappings
                ? Task.FromException<IReadOnlyList<Resource>>(new Exception("private details"))
                : Task.FromResult<IReadOnlyList<Resource>>(State.Inventory ?? (State.Populated ? [State.Mapping] : [])),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    public class UnusedRoutes : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            Task.FromResult(new CoreShellResolvedTarget((CoreShellTarget)args![0]!, "#"));
    }
    public class AuthorizationProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => true;
    }
    public class UserSettingsProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Task.FromResult<CloudShellUserSetting?>(null);
    }
    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation() => Initialize("http://localhost/", "http://localhost/resources");
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
