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
        Assert.DoesNotContain("Open a resource to investigate", html);
    }

    [Fact]
    public async Task MissingLifecycleIsNotCountedAsUnknown()
    {
        var resource = new Resource("network", "Network", "Network", "Test", "local", null, [], "1", DateTimeOffset.UtcNow, []);
        var html = await RenderAsync(new([resource, resource with { Id = "unknown", State = ResourceState.Unknown }], null, null, false, null, null, r => r.Name));
        Assert.Contains("No lifecycle", html);
        Assert.Contains("Unknown", html);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "<strong[^>]*>1</strong>").Count);
    }

    private static async Task<string> RenderAsync(OperationsWorkspaceContext context)
    {
        var services = new ServiceCollection();
        services.AddLogging();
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
