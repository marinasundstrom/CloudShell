using CloudShell.Hosting.ResourceManager;
using CloudShell.ResourceHost;
using CloudShell.ResourceHost.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Sample.Tests;

public sealed class SampleServicePaneTests
{
    [Fact]
    public async Task WidgetLinksToDetailsWithoutRepeatingDependencyList()
    {
        var html = await Render<SampleOperationsSummary>();
        Assert.Contains("Service summary", html);
        Assert.Contains("href=\"/resources/sample%3Aapi?pane=", html);
        Assert.Contains("sample-details", html);
        Assert.DoesNotContain("Sample Database", html);
    }

    [Fact]
    public async Task DetailsLinkOnlyVisibleDependenciesAndShowTheirCurrentProgress()
    {
        var html = await Render<SampleServiceDetails>();
        Assert.Contains("Sample Database", html);
        Assert.Contains("href=\"/resources/sample%3Adatabase\"", html);
        Assert.Contains("Restarting", html);
        var restricted = await Render<SampleServiceDetails>(hideDatabase: true);
        Assert.Contains("Unavailable", restricted);
        Assert.DoesNotContain("database", restricted, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("No declared dependencies", await Render<SampleServiceDetails>("sample:worker"));
    }

    private static async Task<string> Render<T>(string id = "sample:api", bool hideDatabase = false) where T : IComponent
    {
        var resources = new SampleResourceProvider(new ConfigurationBuilder().Build()).GetResources();
        var selected = resources.Single(item => item.Id == id);
        var context = new OperationsWorkspaceContext(hideDatabase ? [selected] : resources,
            selected, id, false, null, null, item => item.EffectiveDisplayName)
        {
            GetLifecycleProgressLabel = item => item.Id == "sample:database" ? "Restarting" : null
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJsRuntime>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            RenderFragment content = builder => { builder.OpenComponent<T>(0); builder.CloseComponent(); };
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Value"] = context, ["ChildContent"] = content
            });
            var rendered = await renderer.RenderComponentAsync<CascadingValue<OperationsWorkspaceContext>>(parameters);
            return rendered.ToHtmlString();
        });
    }

    private sealed class PrerenderJsRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new InvalidOperationException();
    }
}
