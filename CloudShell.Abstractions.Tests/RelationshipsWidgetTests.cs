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

public sealed class RelationshipsWidgetTests
{
    [Fact]
    public async Task SelectedResourceIsHighlightedAndBothDependenciesAreInTheOtherColumn()
    {
        Resource Create(string id) => new(id, id, "Application", "Test", "local", ResourceState.Stopped,
            [], "1", DateTimeOffset.UnixEpoch, []);
        var selected = Create("selected") with { DependsOn = ["first", "second"] };
        var context = new OperationsWorkspaceContext([selected, Create("first"), Create("second")], selected,
            selected.Id, false, null, null, resource => resource.Name);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton(new ShellCatalog(new CloudShellExtensionRegistry(), new InMemoryCloudShellExtensionActivationStore()));
        services.AddSingleton<IJSRuntime, PrerenderJsRuntime>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync<CascadingValue<OperationsWorkspaceContext>>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    ["Value"] = context,
                    ["ChildContent"] = (RenderFragment)(builder => { builder.OpenComponent<RelationshipsWidget>(0); builder.CloseComponent(); })
                }));
            return rendered.ToHtmlString();
        });
        Assert.Contains("resource-graph-node selected", html);
        Assert.Contains("x=\"306\" y=\"24\"", html);
        Assert.Contains("x=\"306\" y=\"128\"", html);
        Assert.Contains("Scrollable resource relationships", html);
    }

    private sealed class PrerenderJsRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("No JavaScript during prerender.");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
