using CloudShell.Abstractions.Extensions;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Operations;
using CloudShell.Hosting.Components.ResourceManager;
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
    [Theory]
    [InlineData(null, "/resources/graph")]
    [InlineData("app:team/orders + Europe", "/resources/graph?resourceId=app%3Ateam%2Forders%20%2B%20Europe")]
    public async Task GraphLinkRetainsDashboardScope(string? id, string expected)
    {
        var app = Create(id ?? "app") with { DependsOn = ["store"] };
        var context = new OperationsWorkspaceContext([app, Create("store")], id is null ? null : app,
            id, false, null, null, resource => resource.Name);
        Assert.Contains($"href=\"{expected}\"", await RenderAsync(context));
    }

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
    public async Task DiagramKeepsEachNameAndReportedStateInOneCardLink()
    {
        var selected = Create("app") with { DependsOn = ["volume", "network"] };
        var volume = Create("volume") with { Name = "International fulfillment archive volume", State = ResourceState.Running };
        var network = Create("network") with { State = null };
        var context = new OperationsWorkspaceContext([selected, volume, network], selected,
            selected.Id, false, null, null, resource => resource.Name);
        var html = await RenderAsync(context, diagramOnly: true);
        var cards = html.Split("<foreignObject").Skip(1).Select(part => part.Split("</foreignObject>")[0]).ToArray();
        Assert.Equal(3, cards.Length);
        foreach (var resource in context.Resources)
        {
            var card = Assert.Single(cards, item => item.Contains($"href=\"/resources/{resource.Id}\""));
            var link = card.Split("<fluent-anchor").Single(part => part.Contains("</fluent-anchor>")).Split("</fluent-anchor>")[0];
            Assert.Contains(resource.Name, link);
            Assert.Equal(resource.State.HasValue, link.Contains("relationship-node-state"));
            if (resource.State is { } state) Assert.Contains(state.ToString(), link);
        }
    }

    [Fact]
    public async Task DiagramDistinguishesSimilarNamesAndExplainsOnlyVisibleConnections()
    {
        var app = Create("app") with { DependsOn = ["first", "second"] };
        const string prefix = "InternationalFulfillmentWarehouseReservationServiceEuropeWest-";
        var first = Create("first") with { Name = prefix + "01" };
        var second = Create("second") with { Name = prefix + "02" };
        var context = new OperationsWorkspaceContext([app, first, second], app,
            app.Id, false, null, null, resource => resource.Name);
        var html = System.Net.WebUtility.HtmlDecode(await RenderAsync(context, diagramOnly: true));
        var legend = html.Split("class=\"relationship-legend\"")[1].Split("</div>")[0];
        Assert.Contains("Dependency", legend);
        Assert.DoesNotContain("Parent", legend);
        Assert.DoesNotContain("Owner", legend);
        Assert.Contains("West-01</span>", html);
        Assert.Contains("West-02</span>", html);
        Assert.Contains($"aria-label=\"{first.Name}", html);
        Assert.Contains($"aria-label=\"{second.Name}", html);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RelationshipLinksIncludePendingActionsBeforeStateRefresh(bool system)
    {
        var app = Create("app") with { DependsOn = ["worker"] };
        var worker = Create("worker") with { State = ResourceState.Running };
        var context = new OperationsWorkspaceContext([app, worker], system ? null : app,
            system ? null : app.Id, false, null, null, resource => resource.Name)
        {
            GetLifecycleProgressLabel = resource => resource.Id == worker.Id ? "Restarting" : null
        };
        var html = await RenderAsync(context);
        var links = html.Split("<fluent-anchor").Skip(1)
            .Select(part => part.Split("</fluent-anchor>")[0])
            .Where(link => link.Contains("/resources/worker")).ToArray();
        Assert.Equal(system ? 1 : 2, links.Length);
        Assert.All(links, link =>
        {
            Assert.Contains("Restarting", link);
            Assert.Contains("state-progress-indicator", link);
            Assert.DoesNotContain("Running", link);
        });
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
        var html = await RenderAsync(context, diagramOnly: true);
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
    public async Task LargeNeighborhoodPagesCompleteRelationships(bool system)
    {
        var peers = Enumerable.Range(1, 25).Select(i => Create($"peer-{i:00}")).ToArray();
        var selected = Create("selected") with { DependsOn = peers.Select(r => r.Id).ToArray() };
        var context = new OperationsWorkspaceContext([selected, .. peers], system ? null : selected,
            system ? null : selected.Id, system, null, null, resource => resource.Name);
        var html = await RenderAsync(context);
        if (system)
        {
            Assert.Contains("Next relationships", html);
            Assert.Equal(5, html.Split("class=\"relationship-direction\"").Length - 1);
            Assert.Contains("href=\"/resources/peer-05\"", html);
            Assert.DoesNotContain("href=\"/resources/peer-06\"", html);
            Assert.Contains("href=\"/resources/selected\"", html);
        }
        else
        {
            Assert.Contains("Next related resources", html);
            Assert.Contains("resource-graph-node selected", html);
            Assert.DoesNotContain("href=\"/resources/peer-04\"", html);
        }
        Assert.Contains("Open full graph", html);
        Assert.DoesNotContain("href=\"/resources/peer-25\"", html);
        Assert.Equal(system ? 0 : 4, System.Text.RegularExpressions.Regex.Matches(html, "<g class=\"resource-graph-node").Count);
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
        var peers = ResourceRelationshipPreview.RelatedResources(context.Resources, selected.Id);
        Assert.Equal(["child", "dependency", "dependent", "owned", "owner", "parent"], peers.Select(r => r.Id));
        Assert.Contains("Next related resources", html);
        Assert.DoesNotContain("unrelated", html);
        Assert.DoesNotContain("Showing 24", html);
        Assert.Contains("resource-graph-node selected", html);
    }

    [Fact]
    public async Task IsolatedAndHiddenTargetsDoNotCreateMisleadingNodes()
    {
        var selected = Create("app") with { DependsOn = ["hidden", "APP"] };
        var context = new OperationsWorkspaceContext([selected, Create("isolated")], selected,
            selected.Id, false, null, null, resource => resource.Name);
        var html = await RenderAsync(context);
        Assert.Contains("No visible relationships.", html);
        Assert.DoesNotContain("resource-graph-node", html);
        Assert.DoesNotContain("No visible relationships.", await RenderAsync(context with { IsLoading = true }));
        Assert.DoesNotContain("No visible relationships.", await RenderAsync(context with { Error = "Unavailable" }));
    }

    [Fact]
    public async Task SystemRowsPreserveDirectionAndDifferentKindsWithoutDuplicateOrHiddenTargets()
    {
        var source = Create("api") with { DependsOn = ["DB", "db", "hidden", "API"], ParentResourceId = "DB" };
        var target = Create("db") with { OwnerResourceId = "api" };
        var context = new OperationsWorkspaceContext([source, target, Create("isolated")], null,
            null, false, null, null, resource => resource.Name);
        var html = await RenderAsync(context);
        var rows = html.Split("<li").Skip(1).Select(part => part.Split("</li>")[0]).ToArray();
        Assert.Equal(3, rows.Length);
        Assert.DoesNotContain("/resources/hidden", html);
        Assert.DoesNotContain("/resources/isolated", html);
        foreach (var (label, from, to) in new[] { ("Depends on", "api", "db"), ("Child of", "api", "db"), ("Owned by", "db", "api") })
        {
            var row = Assert.Single(rows, row => row.Contains(label));
            Assert.Contains($"/resources/{from}", row.Split(label)[0]);
            Assert.Contains($"/resources/{to}", row.Split(label)[1]);
        }
    }

    [Fact]
    public async Task SharedTargetAppearsOncePerPageForMatchingKinds()
    {
        var peers = Enumerable.Range(1, 6).Select(i => Create($"api-{i}") with { DependsOn = ["DB"] });
        var context = new OperationsWorkspaceContext([Create("db"), .. peers], null,
            null, false, null, null, resource => resource.Name);
        var html = await RenderAsync(context);
        Assert.Equal(2, html.Split("href=\"/resources/db\"").Length);
        Assert.Contains("Depend on", html);
        Assert.Contains("/resources/api-5", html);
        Assert.DoesNotContain("/resources/api-6", html);
        Assert.Contains("Next relationships", html);
    }

    [Fact]
    public void SystemConnectionsKeepEveryCompletePairBeyondTheFirstPage()
    {
        var sources = Enumerable.Range(1, 13).Select(i => Create($"a{i:00}") with { DependsOn = [$"Z{i:00}"] });
        var targets = Enumerable.Range(1, 13).Select(i => Create($"z{i:00}"));
        var visible = ResourceRelationshipPreview.VisibleResources([Create("aaa"), .. sources, .. targets]);
        var edges = ResourceRelationshipPreview.Connections(visible, null).ToArray();
        Assert.Equal(13, edges.Length);
        Assert.All(edges, edge => Assert.Equal("z" + edge.From[1..], edge.To));
    }

    private static Resource Create(string id) => new(id, id, "Application", "Test", "local", ResourceState.Stopped,
        [], "1", DateTimeOffset.UnixEpoch, []);

    private static async Task<string> RenderAsync(OperationsWorkspaceContext context, bool diagramOnly = false)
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
                    ["ChildContent"] = (RenderFragment)(builder =>
                    {
                        if (diagramOnly)
                        {
                            builder.OpenComponent<ResourceRelationshipDiagram>(0);
                            builder.AddAttribute(1, "Resources", context.Resources);
                            builder.AddAttribute(2, "GetLabel", context.GetLabel);
                            builder.AddAttribute(3, "SelectedResourceId", context.ResourceId);
                        }
                        else builder.OpenComponent<RelationshipsWidget>(4);
                        builder.CloseComponent();
                    })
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
