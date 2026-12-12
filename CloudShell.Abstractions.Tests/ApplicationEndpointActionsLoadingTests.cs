using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers.UI.Shared.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ApplicationEndpointActionsLoadingTests
{
    [Fact]
    public async Task PendingTunnelLookupDoesNotBlockBalancerOrDnsActions()
    {
        var pending = new TaskCompletionSource<ResourceDefinitionSchemaCatalogSnapshot>();
        var calls = 0;
        await Render(async (renderer, state) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedActions>(Parameters("first"));
            await state.Component!.SetParametersAsync(Parameters("first"));
            Assert.Equal(1, calls);
            var html = rendered.ToHtmlString();
            Assert.Contains("Checking development tunnel", html);
            Assert.Contains("Add load-balancer route", html);
            Assert.Contains("Add name mapping", html);
            pending.SetResult(new([], [], []));
            await rendered.QuiescenceTask;
        }, new() { Schema = () => { calls++; return pending.Task; } });
    }

    [Fact]
    public async Task BalancerFailureLeavesDnsAvailableWithoutInventingFallbackRoute()
    {
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedActions>(Parameters("first"));
            var html = rendered.ToHtmlString();
            Assert.Contains("Retry load balancers", html);
            Assert.Contains("Add name mapping", html);
            Assert.DoesNotContain("Add load-balancer route", html);
            Assert.DoesNotContain("private diagnostics", html);
        }, new() { FailGroups = true });
    }

    [Fact]
    public async Task TunnelFailureLeavesOtherActionsAvailable()
    {
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedActions>(Parameters("first"));
            var html = rendered.ToHtmlString();
            Assert.Contains("Retry tunnels", html);
            Assert.Contains("Add load-balancer route", html);
            Assert.Contains("Add name mapping", html);
            Assert.DoesNotContain("private diagnostics", html);
        }, new() { Schema = () => Task.FromException<ResourceDefinitionSchemaCatalogSnapshot>(new Exception("private diagnostics")) });
    }

    [Fact]
    public async Task LateTunnelLookupCannotPublishTargetsForNewSelection()
    {
        var pending = new TaskCompletionSource<ResourceDefinitionSchemaCatalogSnapshot>();
        var calls = 0;
        await Render(async (renderer, state) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedActions>(Parameters("first"));
            await state.Component!.SetParametersAsync(Parameters("second"));
            pending.SetResult(new([new CloudShell.ControlPlane.Providers.DevTunnelResourceTypeProvider().TypeDefinition], [], []));
            await rendered.QuiescenceTask;
            Assert.DoesNotContain("Configure dev tunnel", rendered.ToHtmlString());
            Assert.Contains("second", rendered.ToHtmlString());
        }, new() { Schema = () => ++calls == 1 ? pending.Task : Task.FromResult<ResourceDefinitionSchemaCatalogSnapshot>(new([], [], [])) });
    }

    [Fact]
    public async Task SelectedEndpointDrivesDnsBalancerAndTunnelLinksAcrossRefresh()
    {
        var app = new Resource("api", "API", "Container app", "test", "local", ResourceState.Running,
            [new("sql", "tcp", TargetPort: 1433), new("web", "http", TargetPort: 8080)],
            "1", DateTimeOffset.UtcNow, [], TypeId: "application.container-app");
        ParameterView Show(Resource resource) => ParameterView.FromDictionary(
            new Dictionary<string, object?> { ["Resource"] = resource });
        await Render(async (renderer, state) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedActions>(Show(app));
            Assert.Contains("Configure dev tunnel", rendered.ToHtmlString());
            Assert.Equal(3, rendered.ToHtmlString().Split("targetEndpointName=web").Length - 1);
            state.Component!.Choose("sql");
            await state.Component.SetParametersAsync(Show(app));
            var html = rendered.ToHtmlString();
            Assert.Equal(2, html.Split("targetEndpointName=sql").Length - 1);
            Assert.Contains("routeKind=tcp", html);
            Assert.DoesNotContain("Configure dev tunnel", html);
            await state.Component.SetParametersAsync(Show(app with { Endpoints = [app.Endpoints[1]] }));
            Assert.DoesNotContain("targetEndpointName=sql", rendered.ToHtmlString());
            Assert.Contains("Configure dev tunnel", rendered.ToHtmlString());
        }, new() { Schema = () => Task.FromResult(new ResourceDefinitionSchemaCatalogSnapshot(
            [new CloudShell.ControlPlane.Providers.DevTunnelResourceTypeProvider().TypeDefinition], [], [])) });
    }

    private static ParameterView Parameters(string id) => ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        ["Resource"] = new Resource(id, id, "Container app", "test", "local", ResourceState.Running,
            [new("web", "http", TargetPort: 8080)], "1", DateTimeOffset.UtcNow, [], TypeId: "application.container-app")
    });
    private static async Task Render(Func<HtmlRenderer, State, Task> test, State state)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(state);
        services.AddSingleton(Create<IResourceManager>(state));
        services.AddSingleton(Create<IResourceTemplateManager>(state));
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer, state));
    }
    private static T Create<T>(State state) where T : class
    {
        var service = DispatchProxy.Create<T, ManagerProxy>();
        ((ManagerProxy)(object)service).State = state;
        return service;
    }
    public sealed class State
    {
        public CapturedActions? Component;
        public bool FailGroups;
        public Func<Task<ResourceDefinitionSchemaCatalogSnapshot>> Schema = () => Task.FromResult<ResourceDefinitionSchemaCatalogSnapshot>(new([], [], []));
    }
    public sealed class CapturedActions : ApplicationEndpointActions
    {
        public void Choose(string name) =>
            typeof(ApplicationEndpointActions).GetProperty("SelectedName", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(this, name);
        [Inject] public State State { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); State.Component = this; }
    }
    public class ManagerProxy : DispatchProxy
    {
        public State State = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceDefinitionSchemaCatalogAsync" => State.Schema(),
            "GetResourceGroupForResourceAsync" => State.FailGroups ? Task.FromException<ResourceGroup?>(new Exception("private diagnostics")) : Task.FromResult<ResourceGroup?>(null),
            "ListResourcesAsync" => Task.FromResult<IReadOnlyList<Resource>>([]),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
