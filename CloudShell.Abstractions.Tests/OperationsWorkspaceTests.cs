using System.Text.Json;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class OperationsWorkspaceTests
{
    [Theory]
    [InlineData("resources", null, "resources")]
    [InlineData("resources?operation=dashboard", null, "dashboard")]
    [InlineData("resources?operation=logs&resourceId=app%2Fapi", "app/api", "logs")]
    [InlineData("resources/app%2Fapi", "app/api", "dashboard")]
    [InlineData("resources/app%2Fapi/dashboard", "app/api", "dashboard")]
    [InlineData("resources/app%2Fapi/traces?traceId=abc", "app/api", "traces")]
    public void Parse_DistinguishesInventorySystemAndResourceScope(string uri, string? id, string pane)
    {
        var result = OperationsNavigation.Parse(uri);
        Assert.Equal(id, result.ResourceId);
        Assert.Equal(pane, result.Pane);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("apps/team:api")]
    public void CustomPaneLinksPreserveScopeAndEncodeTheSection(string? resourceId)
    {
        var section = new CoreShell.CoreShellSectionId("provider/details & status");
        var href = OperationsNavigation.CustomPane(resourceId, section);
        Assert.Equal((resourceId, "dashboard"), OperationsNavigation.Parse(href));
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri("http://localhost" + href).Query);
        Assert.Equal(section.Value, query["pane"].ToString());
    }

    [Theory]
    [InlineData("dashboard")]
    [InlineData("logs")]
    [InlineData("traces")]
    public void ResourceLinksRoundTripOpaqueIds(string pane)
    {
        var href = OperationsNavigation.Pane("apps/team:api", pane);
        var parsed = OperationsNavigation.Parse(href);
        Assert.Equal("apps/team:api", parsed.ResourceId);
        Assert.Equal(pane, parsed.Pane);
    }

    [Fact]
    public void SystemOperationalLinksStayInsideResources()
    {
        Assert.StartsWith("/resources?", OperationsNavigation.Pane(null, "logs"));
        Assert.StartsWith("/resources?", OperationsNavigation.Pane(null, "traces"));
    }

    [Theory]
    [InlineData("logs")]
    [InlineData("traces")]
    [InlineData("metrics")]
    public void ResourceTelemetryRoutesUseTheSharedExplorerPage(string pane)
    {
        // These literal routes must outrank UpdateResource's generic provider-view route,
        // including resources whose provider contributes no telemetry tab.
        var routes = typeof(CloudShell.Hosting.Components.Pages.Resources.Resources)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .Select(route => route.Template);
        Assert.Contains("/resources/{ResourceId}/" + pane, routes);
    }

    [Fact]
    public void DashboardKeysSeparateEnvironmentAndScopes()
    {
        var keys = new[] { OperationsDashboardLayout.SettingKey("a", null), OperationsDashboardLayout.SettingKey("a", "system"), OperationsDashboardLayout.SettingKey("b", null), OperationsDashboardLayout.SettingKey("a", "other") };
        Assert.Equal(4, keys.Distinct().Count());
    }

    [Fact]
    public void ExtensionDefaultsPairCardsAcrossWideWidgetsWithoutReorderingSavedLayouts()
    {
        var defaults = OperationsDashboardLayout.ArrangeDefaults([
            ("status", false), ("capacity", false), ("endpoints", false),
            ("relationships", true), ("traffic", true), ("activity", false), ("logs", false)]);
        Assert.Equal(new[] { "status", "capacity", "endpoints", "activity", "relationships", "traffic", "logs" }, defaults);

        const string saved = """{"Version":1,"Widgets":["endpoints","relationships","activity"]}""";
        Assert.Equal(new[] { "endpoints", "relationships", "activity" }, OperationsDashboardLayout.Parse(saved, defaults).Widgets);
    }

    [Fact]
    public void LayoutRetainsMissingWidgetsAndExplicitEmptyDashboard()
    {
        Assert.Equal(new[] { "missing-extension" }, OperationsDashboardLayout.Parse("{\"Version\":1,\"Widgets\":[\"missing-extension\"]}", ["default"]).Widgets);
        Assert.Empty(OperationsDashboardLayout.Parse("{\"Version\":1,\"Widgets\":[]}", ["default"]).Widgets);
        Assert.Equal(new[] { "default" }, OperationsDashboardLayout.Parse(null, ["default"]).Widgets);
    }

    [Theory]
    [InlineData("{\"Version\":2,\"Widgets\":[]}")]
    [InlineData("{\"Version\":1,\"Widgets\":[\"duplicate\",\"duplicate\"]}")]
    [InlineData("{\"Version\":1,\"Widgets\":null}")]
    [InlineData("not json")]
    public void LayoutRejectsInvalidOrUnsupportedState(string json) => Assert.Throws<JsonException>(() => OperationsDashboardLayout.Parse(json, []));

    [Fact]
    public void ConfigurationAndCustomOperationsAreExplicitlySeparated()
    {
        var custom = new ResourceTabContribution(new ResourceViewId(ResourceTabGroupIds.General, "custom"), "Custom", 10, typeof(object), IsOperational: true);
        Assert.True(OperationsNavigation.IsOperational(custom));
        Assert.False(OperationsNavigation.IsOperational(custom with { IsOperational = false }));
        Assert.True(OperationsNavigation.IsOperational(ResourcePredefinedViewIds.Logs));
        Assert.True(OperationsNavigation.IsOperational(ResourcePredefinedViewIds.Recovery));
        Assert.False(OperationsNavigation.IsOperational(ResourcePredefinedViewIds.Configuration));
        Assert.False(OperationsNavigation.IsOperational(ResourcePredefinedViewIds.Environment));
    }

    [Fact]
    public void ResourceOnlyContributionsDoNotLeakIntoSystemDashboard()
    {
        var system = new OperationsWorkspaceContext([], null, null, false, null, null, r => r.Name);
        Assert.False(OperationsContributions.Applies(new Dictionary<string,string> { [OperationsWorkspaceIds.Scope] = "resource" }, system));
        Assert.False(OperationsContributions.Applies(new Dictionary<string,string> { [OperationsWorkspaceIds.ResourceType] = "sql.server" }, system));
        Assert.True(OperationsContributions.Applies(new Dictionary<string,string> { [OperationsWorkspaceIds.Scope] = "system" }, system));
    }
    [Theory]
    [InlineData("a", "c", true, "b,c,a")]
    [InlineData("c", "a", false, "c,a,b")]
    [InlineData("a", "b", false, "a,b,c")]
    [InlineData("c", "a", true, "a,c,b")]
    [InlineData("a", "a", true, "a,b,c")]
    [InlineData("missing", "b", true, "a,b,c")]
    [InlineData("a", "missing", false, "a,b,c")]
    public void DashboardDropReordersWithoutLosingWidgets(string source, string target, bool after, string expected)
    {
        List<string> widgets = ["a", "b", "c"];
        OperationsDashboardLayout.Reorder(widgets, source, target, after);
        Assert.Equal(expected.Split(','), widgets);
    }
}
