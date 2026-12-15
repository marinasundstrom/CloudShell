using System.Reflection;
using CoreShell;
using CloudShell.Abstractions.Extensions;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Operations;
using CloudShell.Hosting.ResourceManager;
using CloudShell.Hosting.Shell;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class StatusWidgetTests
{
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "private backend error")]
    public async Task UnavailableInventoryDoesNotPresentAZeroTotal(bool loading, string? error)
    {
        var html = await RenderAsync(new([], null, null, loading, error, null, r => r.Name));
        Assert.DoesNotContain("Resource lifecycle summary", html);
        Assert.DoesNotContain("private backend error", html);
        Assert.Contains(loading ? "Loading resource inventory" : "Use Refresh", html);
    }

    [Fact]
    public async Task FailedRefreshRetainsCountsAndExplainsStaleness()
    {
        var resource = new Resource("worker", "Worker", "Application", "Test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, []);
        var html = await RenderAsync(new([resource], null, null, false, "private backend error", null, r => r.Name));
        Assert.Contains("Showing the last available inventory.", html);
        Assert.Contains("Resource lifecycle summary", html);
        Assert.Contains("Running", html);
        Assert.DoesNotContain("private backend error", html);
    }

    [Fact]
    public async Task LoadedEmptyInventoryShowsLegitimateZeroTotal()
    {
        var html = await RenderAsync(new([], null, null, false, null, null, r => r.Name));
        Assert.Contains("Resource lifecycle summary", html);
        Assert.Matches("<strong[^>]*>0</strong>", html);
        Assert.Contains("No resources in this inventory.", html);
        Assert.DoesNotContain("/resources?state=", html);
        Assert.DoesNotContain("Open a resource to investigate", html);
    }

    [Fact]
    public async Task MissingLifecycleIsNotCountedAsUnknown()
    {
        var resource = new Resource("network", "Network", "Network", "Test", "local", null, [], "1", DateTimeOffset.UtcNow, []);
        var html = await RenderAsync(new([resource, resource with { Id = "unknown", State = ResourceState.Unknown }], null, null, false, null, null, r => r.Name));
        Assert.Contains("/resources?state=all", html);
        Assert.Contains("/resources?state=none", html);
        Assert.Contains("/resources?state=Unknown", html);
        Assert.Contains("No lifecycle", html);
        Assert.Contains("Unknown", html);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "<strong[^>]*>1</strong>").Count);
    }

    [Fact]
    public void LifecycleLinksRoundTripOnlyNamedStatesAndExplicitScopes()
    {
        foreach (var state in Enum.GetValues<ResourceState>())
        {
            var href = OperationsNavigation.InventoryByState(state);
            Assert.Equal((null, "resources"), OperationsNavigation.Parse(href));
            Assert.Equal(state.ToString(), OperationsNavigation.InventoryStateFilter(href.Split('=').Last()));
        }
        Assert.Equal("", OperationsNavigation.InventoryStateFilter("all"));
        Assert.Equal(OperationsNavigation.NoLifecycle, OperationsNavigation.InventoryStateFilter("none"));
        Assert.Equal("Running", OperationsNavigation.InventoryStateFilter("running"));
        Assert.Null(OperationsNavigation.InventoryStateFilter("0"));
        Assert.Null(OperationsNavigation.InventoryStateFilter("Running,Stopped"));
    }

    [Theory]
    [InlineData("Degraded", "Degraded")]
    [InlineData("running", "Running")]
    [InlineData("none", "none")]
    [InlineData("all", "")]
    public void BackToSameInventoryKeepsRefinementsWhileFreshLinksResetThem(string query, string current)
    {
        Assert.Null(OperationsNavigation.InventoryStateFilter(query, current));
        Assert.Equal(current, OperationsNavigation.InventoryStateFilter(query));
        Assert.Equal(current, OperationsNavigation.InventoryStateFilter(query, "Stopped"));
    }

    [Fact]
    public async Task HealthCountsOnlyIncludeVisibleResourcesWithChecks()
    {
        var worker = new Resource("worker", "Worker", "Application", "Test", "local", ResourceState.Running, [],
            "1", DateTimeOffset.UtcNow, [], HealthChecks: [new("/health")]);
        var context = new OperationsWorkspaceContext(
            [worker, worker with { Id = "pending" }, worker with { Id = "other", HealthChecks = [] }],
            null, null, false, null, null, r => r.Name)
        {
            Health = new Dictionary<string, ResourceHealthSummary>
            {
                ["worker"] = new("worker", ResourceHealthStatus.Unhealthy, DateTimeOffset.UtcNow, []),
                ["hidden"] = new("hidden", ResourceHealthStatus.Healthy, DateTimeOffset.UtcNow, [])
            }
        };
        var html = await RenderAsync(context);
        Assert.Contains("/health?status=unhealthy", html);
        Assert.Contains("/health?status=pending", html);
        Assert.Contains("Not checked (1)", html);
        Assert.DoesNotContain("status=healthy", html);
    }

    public class Routes : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            Task.FromResult(new CoreShellResolvedTarget((CoreShellTarget)args![0]!, "#"));
    }

    private static async Task<string> RenderAsync(OperationsWorkspaceContext context)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(DispatchProxy.Create<ICoreShellRouteService, Routes>());
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton(new ShellCatalog(new CloudShellExtensionRegistry(), new InMemoryCloudShellExtensionActivationStore()));
        services.AddSingleton<IJSRuntime, PrerenderJsRuntime>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync<CascadingValue<OperationsWorkspaceContext>>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    ["Value"] = context,
                    ["ChildContent"] = (RenderFragment)(builder => { builder.OpenComponent<StatusWidget>(0); builder.CloseComponent(); })
                }));
            return rendered.ToHtmlString();
        });
    }

    private sealed class PrerenderJsRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("No JavaScript during prerender.");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
