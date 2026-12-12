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
        var selected = Create("selected") with { DependsOn = ["first", "second"] };
        var context = new OperationsWorkspaceContext([selected, Create("first"), Create("second")], selected,
            selected.Id, false, null, null, resource => resource.Name);
        var html = await RenderAsync(context);
        Assert.Contains("resource-graph-node selected", html);
        Assert.Contains("x=\"306\" y=\"24\"", html);
        Assert.Contains("x=\"306\" y=\"128\"", html);
        Assert.Contains("Scrollable resource relationships", html);
    }

    [Fact]
    public async Task CompactRelationshipsGroupChildrenAndKeepDistinctDirections()
    {
        var selected = Create("service") with { DependsOn = ["DB", "db", "hidden"] };
        var context = new OperationsWorkspaceContext([selected, Create("db"),
            Create("replica1") with { ParentResourceId = "SERVICE" },
            Create("replica2") with { ParentResourceId = "service" },
            Create("worker") with { DependsOn = ["service"] },
            Create("owned") with { OwnerResourceId = "service" }],
            selected, selected.Id, false, null, null, resource => resource.Name);
        var html = await RenderAsync(context);
        var stack = html.Split("class=\"relationship-stack\"").Last();
        Assert.DoesNotContain("/resources/hidden", stack);
        Assert.Contains("aria-current=\"page\"", stack);
        Assert.Contains("Dependency", stack);
        Assert.Contains("Dependents", stack);
        Assert.Contains("Owned resources", stack);
        Assert.Equal(2, stack.Split("Child resources").Length);
        foreach (var id in new[] { "service", "db", "replica1", "replica2", "worker", "owned" })
            Assert.Equal(2, stack.Split($"href=\"/resources/{id}\"").Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LargeNeighborhoodReportsPreviewLimit(bool system)
    {
        var peers = Enumerable.Range(1, 25).Select(i => Create($"peer-{i:00}")).ToArray();
        var selected = Create("selected") with { DependsOn = peers.Select(r => r.Id).ToArray() };
        var context = new OperationsWorkspaceContext([selected, .. peers], system ? null : selected,
            system ? null : selected.Id, system, null, null, resource => resource.Name);
        var html = await RenderAsync(context);
        Assert.Contains("Showing 24 of 26 resources", html);
        Assert.Contains("Open full graph", html);
        Assert.DoesNotContain("href=\"/resources/peer-25\"", html);
        Assert.Equal(24, System.Text.RegularExpressions.Regex.Matches(html, "<g class=\"resource-graph-node").Count);
    }

    [Fact]
    public async Task NeighborhoodMatchesReferencesWithoutCaseSensitivity()
    {
        var selected = Create("selected") with { DependsOn = ["DEPENDENCY"], ParentResourceId = "PARENT", OwnerResourceId = "OWNER" };
        var context = new OperationsWorkspaceContext([selected, Create("dependency"), Create("parent"), Create("owner"),
            Create("dependent") with { DependsOn = ["SELECTED"] },
            Create("child") with { ParentResourceId = "SELECTED" },
            Create("owned") with { OwnerResourceId = "SELECTED" }, Create("unrelated")],
            selected, "SELECTED", false, null, null, resource => resource.Name);
        var html = await RenderAsync(context);
        foreach (var name in new[] { "dependency", "parent", "owner", "dependent", "child", "owned" })
            Assert.Contains($"href=\"/resources/{name}\"", html);
        Assert.DoesNotContain("unrelated", html);
        Assert.DoesNotContain("Showing 24", html);
        Assert.Contains("resource-graph-node selected", html);
    }

    private static Resource Create(string id) => new(id, id, "Application", "Test", "local", ResourceState.Stopped,
        [], "1", DateTimeOffset.UnixEpoch, []);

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
                    ["ChildContent"] = (RenderFragment)(builder => { builder.OpenComponent<RelationshipsWidget>(0); builder.CloseComponent(); })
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
