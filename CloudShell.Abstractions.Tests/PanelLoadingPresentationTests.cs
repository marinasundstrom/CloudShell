using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Components;
using CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages;
using CloudShell.Hosting.Components.Pages.Logs;
using CloudShell.Hosting.Components.Layout;
using CloudShell.Hosting.Components.Operations;
using CloudShell.Hosting.Components.Pages.Observability;
using CoreShell;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class PanelLoadingPresentationTests
{
    [Theory]
    [InlineData(0, -1, "No matches", false, false)]
    [InlineData(1, 0, "1 of 1", false, false)]
    [InlineData(1, -1, "1", false, true)]
    [InlineData(4, 2, "3 of 4", true, true)]
    public async Task MatchControlsReflectCurrentSelection(int count, int index, string status, bool previous, bool next)
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<MatchNavigation>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(MatchNavigation.Count)] = count,
                    [nameof(MatchNavigation.Index)] = index
                }));
            var html = rendered.ToHtmlString();
            Assert.Contains($">{status}</span>", html);
            Assert.Equal(previous, html.Contains("Previous match"));
            Assert.Equal(next, html.Contains("Next match"));
        });
    }

    [Fact]
    public async Task MessageHighlightPreservesCaseAndEncodesProviderText()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<HighlightedText>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(HighlightedText.Text)] = "<test>Line 38</test>",
                    [nameof(HighlightedText.Search)] = "line 38"
                }));
            Assert.Contains("&lt;test&gt;<mark>Line 38</mark>&lt;/test&gt;", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task MessagePreviewKeepsShortTextAndOnlyRendersTheFirstLineOfLongEntries()
    {
        await Render(async renderer =>
        {
            async Task<string> Preview(string message)
            {
                var rendered = await renderer.RenderComponentAsync<ResourceMessagePreview>(
                    ParameterView.FromDictionary(new Dictionary<string, object?>
                    {
                        [nameof(ResourceMessagePreview.Text)] = message,
                        [nameof(ResourceMessagePreview.FullMessageLabel)] = "Read full event"
                    }));
                return System.Net.WebUtility.HtmlDecode(rendered.ToHtmlString());
            }

            var shortText = await Preview("Worker ready\r\n");
            Assert.Contains("Worker ready", shortText);
            Assert.DoesNotContain("Read full event", shortText);

            var lines = await Preview("\n  Timed out\r\n    at ProcessOrder()");
            Assert.Contains("Timed out…", lines);
            Assert.Contains("Read full event", lines);
            Assert.DoesNotContain("ProcessOrder", lines);

            var boundary = new string('a', 109) + "👩‍💻";
            Assert.DoesNotContain("Read full event", await Preview(boundary));
            Assert.Contains(boundary + "…", await Preview(boundary + "tail"));
        });
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    public async Task FittedTagPreviewCountsOnlyTheRemainingSortedTags(int count, int limit)
    {
        await Render(async renderer =>
        {
            var tags = Enumerable.Range(1, count).Reverse().ToDictionary(i => $"owner-{i}", i => $"team-{i}");
            var rendered = await renderer.RenderComponentAsync<ResourceTagPills>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Tags"] = tags, ["MaxTags"] = limit, ["FitWidth"] = true
                }));
            var html = System.Net.WebUtility.HtmlDecode(rendered.ToHtmlString());
            Assert.Contains("tag-pills-fit", html);
            Assert.Contains("title=\"owner-1: team-1\"", html);
            Assert.Equal(count > 1, html.Contains("tag-more-single"));
            foreach (var shown in new[] { 1, limit }.Where(shown => shown < count))
            {
                var remaining = string.Join(", ", Enumerable.Range(shown + 1, count - shown)
                    .Select(i => $"owner-{i}: team-{i}"));
                Assert.Matches($"title=\"{remaining}\"[^>]*>\\+{count - shown}<", html);
            }
        });
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(9, true)]
    public async Task TagInventoryKeepsSmallSetsInlineAndPagesLongLists(int count, bool paged)
    {
        await Render(async renderer =>
        {
            var tags = Enumerable.Range(1, count).Reverse().ToDictionary(i => $"owner-{i}", i => $"team-{i}");
            var rendered = await renderer.RenderComponentAsync<ResourceTagList>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Tags"] = tags }));
            var html = rendered.ToHtmlString();
            Assert.Equal(paged, html.Contains("Search tags"));
            Assert.Equal(paged, html.Contains("Next tags"));
            Assert.Contains("owner-1", html);
            Assert.Contains("team-8", html);
            Assert.DoesNotContain("team-9", html);
        });
    }

    [Fact]
    public async Task AttributeValueTemplateReceivesTheDisplayedKeyAndValue()
    {
        await Render(async renderer =>
        {
            RenderFragment<KeyValuePair<string, string>> template = pair => b => b.AddContent(0, $"Copy {pair.Key} = {pair.Value}");
            var rendered = await renderer.RenderComponentAsync<ResourceAttributeList>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Title"] = "Labels",
                    ["Items"] = new Dictionary<string, string> { ["provider/region"] = "West" },
                    ["ValueTemplate"] = template
                }));
            Assert.Contains("Copy provider/region = West", rendered.ToHtmlString());
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BrokerQueueDepthKeepsMissingCountsDistinctFromMeasuredZero(bool detailed)
    {
        CloudShell.ControlPlane.Providers.RabbitMQQueueDashboardInfo[] queues =
        [
            new("outside", "/", "running", 0, 0, 0, 0, null, null, null),
            new("partial", "/", "running", 1, null, 0, null, null, null, null),
            new("jobs/east", "/", "running", 8, 8, 0, 0, null, null, null)
        ];
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<BrokerQueueDepth>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["ResourceId"] = "broker:one", ["Queues"] = queues, ["Limit"] = 2, ["Detailed"] = detailed
                }));
            var html = rendered.ToHtmlString();
            Assert.Contains("/resources/broker%3Aone/broker-status?queue=jobs%2Feast", html);
            Assert.DoesNotContain("outside", html);
            Assert.Contains("Ready Not reported", html);
            Assert.Contains("Unacknowledged 0", html);
            Assert.Equal(detailed, html.Contains("Consumers Not reported", StringComparison.Ordinal));
            Assert.Equal(detailed, html.Contains("Consumers 0", StringComparison.Ordinal));
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<svg "));
        });
    }

    [Fact]
    public async Task BrokerResolvesCustomAmqpNamesAndShowsAllMappedAddresses()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<RabbitMQBroker>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "broker" }));
            Assert.Contains("Loading Broker", rendered.ToHtmlString());
            Assert.DoesNotContain("unavailable", rendered.ToHtmlString());
            pending.SetResult(new Resource("broker", "Broker", "Broker", "test", "local", ResourceState.Running,
                [new ResourceEndpoint("default", "amqps"), new ResourceEndpoint("management", "https")],
                "1", DateTimeOffset.UtcNow, [], TypeId: "application.rabbitmq",
                EndpointNetworkMappings:
                [
                    ResourceEndpointNetworkMapping.ForEndpoint("broker", "default", "amqps://internal.test", ResourceExposureScope.Private),
                    ResourceEndpointNetworkMapping.ForEndpoint("broker", "default", "amqps://external.test", ResourceExposureScope.Public),
                    ResourceEndpointNetworkMapping.ForEndpoint("broker", "management", "https://admin.test", ResourceExposureScope.Local)
                ]));
            await rendered.QuiescenceTask;
            var html = rendered.ToHtmlString();
            Assert.Equal(2, html.Split("Copy endpoint amqps://internal.test").Length - 1);
            Assert.Contains("Copy endpoint amqps://external.test", html);
            Assert.DoesNotContain("href=\"amqps:", html);
            Assert.Contains("href=\"https://admin.test\"", html);
            Assert.Contains("Open management UI", html);
            Assert.Contains("AMQPS", html);
            var rows = html[html.IndexOf("<tbody", StringComparison.Ordinal)..];
            Assert.True(rows.IndexOf("default", StringComparison.Ordinal) < rows.IndexOf("management", StringComparison.Ordinal));
        }, services => services.AddSingleton(Proxy<IResourceManager>(() => pending.Task)));
    }

    [Theory]
    [InlineData("Affected", "slot-2,slot-7")]
    [InlineData("Running", "slot-1,slot-3,slot-4,slot-5,slot-6")]
    [InlineData("Repaired", "No matching items")]
    public async Task InventoryAppliesOverlappingCategoriesBeforePaging(string category, string expected)
    {
        await Render(async renderer =>
        {
            Func<int, IEnumerable<string>> categories = slot => slot switch
            {
                2 => ["Stopped", "Affected"],
                7 => ["Running", "Affected"],
                _ => ["Running"]
            };
            RenderFragment<IReadOnlyList<int>> page = items => builder =>
                builder.AddContent(0, string.Join(",", items.Select(i => $"slot-{i}")));
            var rendered = await renderer.RenderComponentAsync<ResourceInventory<int>>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Title"] = "Slots",
                    ["Items"] = Enumerable.Range(1, 7).ToArray(),
                    ["SearchText"] = (Func<int, string>)(i => i.ToString()),
                    ["FilterValues"] = categories,
                    ["InitialFilter"] = category,
                    ["ChildContent"] = page
                }));
            var html = rendered.ToHtmlString();
            Assert.Contains(expected, html);
            Assert.Contains("Affected", html);
            Assert.Contains("Running", html);
            if (category == "Repaired") Assert.Contains("Clear filters", html);
        });
    }

    [Theory]
    [InlineData("all", false)]
    [InlineData("Stopped", true)]
    [InlineData("Running", true)]
    public async Task SingleCategoryInventoryKeepsSearchAndAnyActiveFilter(string filter, bool showSelector)
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<ResourceInventoryFilters>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["SearchLabel"] = "Find children",
                    ["Placeholder"] = "Filter children",
                    ["FilterLabel"] = "Child state",
                    ["AllLabel"] = "All states",
                    ["Options"] = new[] { "Stopped", "Stopped" },
                    ["Filter"] = filter
                }));
            var html = rendered.ToHtmlString();
            Assert.Contains("Find children", html);
            Assert.Equal(showSelector, html.Contains("Child state", StringComparison.Ordinal));
            if (showSelector) Assert.Contains("All states", html);
        });
    }

    [Fact]
    public async Task ResourceLinksShowLabelsAndProgressAndOmitAbsentState()
    {
        var network = new Resource("network", "Host network", "Network", "test", "local", null,
            [], "1", DateTimeOffset.UtcNow, []);
        Resource[] items =
        [
            network,
            network with { Id = "db", Name = "Orders", State = ResourceState.Running },
            network with { Id = "worker", Name = "Processor", State = ResourceState.Starting }
        ];
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<ResourceLinkList>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Items"] = items,
                    ["AriaLabel"] = "Child resources",
                    ["GetHref"] = (Func<Resource, string>)(item => $"/resources/{item.Id}"),
                    ["GetLabel"] = (Func<Resource, string>)(item => item.Name),
                    ["GetSummary"] = (Func<Resource, string>)(item => item.Kind),
                    ["GetProgressLabel"] = (Func<Resource, string?>)(item => item.Id == "worker" ? "Starting dependencies" : null)
                }));
            var rows = rendered.ToHtmlString().Split("</li>");
            Assert.Contains("Host network", rows[0]);
            Assert.DoesNotContain("resource-link-state", rows[0]);
            Assert.Contains("/resources/db", rows[1]);
            Assert.Contains("Running", rows[1]);
            Assert.Contains("Starting dependencies", rows[2]);
            Assert.Contains("state-progress", rows[2]);
        });
    }

    [Fact]
    public async Task ResourcePanelRetainsSameResourceOnFailureAndDiscardsOldSelection()
    {
        await Render(async renderer =>
        {
            ResourceDataPanel<string>? panel = null;
            var pending = new TaskCompletionSource<string?>();
            var originalRequest = CancellationToken.None;
            var fail = false;
            Task<string?> Load(string id, CancellationToken token)
            {
                if (id == "old")
                {
                    originalRequest = token;
                    return pending.Task;
                }

                return fail ? Task.FromException<string?>(new Exception("private diagnostics"))
                    : Task.FromResult<string?>("Current data");
            }

            RenderFragment content = builder =>
            {
                builder.OpenComponent<ResourceDataPanel<string>>(0);
                builder.AddAttribute(1, "ResourceId", "old");
                builder.AddAttribute(2, "Title", "Capacity");
                builder.AddAttribute(3, "LoadAsync", (Func<string, CancellationToken, Task<string?>>)Load);
                builder.AddAttribute(4, "ChildContent", (RenderFragment<string>)(data => child => child.AddContent(0, data)));
                builder.AddComponentReferenceCapture(5, instance => panel = (ResourceDataPanel<string>)instance);
                builder.CloseComponent();
            };
            var rendered = renderer.BeginRenderingComponent<ShellPanel>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["ChildContent"] = content }));
            Assert.Contains("Loading Capacity", rendered.ToHtmlString());
            var next = ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "new" });
            await panel!.SetParametersAsync(next);
            Assert.True(originalRequest.IsCancellationRequested);
            pending.SetResult("Old data");
            await rendered.QuiescenceTask;
            Assert.DoesNotContain("Old data", rendered.ToHtmlString());
            fail = true;
            await panel.SetParametersAsync(next);
            Assert.Contains("Current data", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
            fail = false;
            await panel.SetParametersAsync(next);
            Assert.DoesNotContain("Retry", rendered.ToHtmlString());
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/telemetry/traces?traceId=abc123")]
    public async Task LogDetailsShowAvailableFieldsAndKeepTraceIdWithoutNavigation(string? route)
    {
        await Render(async renderer =>
        {
            var entry = new LogEntry(DateTimeOffset.UtcNow, "Rejected", "Error", TraceId: "abc123",
                Attributes: new Dictionary<string, string> { ["region"] = "North", ["unused"] = " " });
            var rendered = await renderer.RenderComponentAsync<LogDetailsBlade>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Entry"] = entry, ["TraceRoute"] = route }));
            var html = rendered.ToHtmlString();
            Assert.Contains("abc123", html);
            Assert.Equal(route is not null, html.Contains("href="));
            Assert.Contains("log-entry-severity error", html);
            Assert.Contains("North", html);
            Assert.DoesNotContain("unused", html);
            Assert.DoesNotContain("Span ID", html);
            Assert.DoesNotContain("Event ID", html);
        });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TelemetryAttributesFilterBlankValuesBeforePaging(bool hideBlank, bool hasNextPage)
    {
        await Render(async renderer =>
        {
            var entries = Enumerable.Range(1, 6).Reverse().ToDictionary(i => $"field-{i}", i => $"value-{i}");
            entries["blank"] = " ";
            var rendered = await renderer.RenderComponentAsync<TelemetryAttributes>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Attributes"] = entries,
                    ["HideBlankValues"] = hideBlank
                }));
            var html = rendered.ToHtmlString();
            Assert.Equal(hasNextPage, html.Contains("Next attributes"));
            Assert.Equal(hasNextPage, html.Contains("Search attributes"));
            Assert.Equal(hideBlank, html.Contains("field-6"));
            Assert.True(html.IndexOf("field-1", StringComparison.Ordinal) < html.IndexOf("field-2", StringComparison.Ordinal));
            Assert.DoesNotContain("fluent-select", html);
        });
    }

    [Theory]
    [InlineData(false, "Total across two series", true)]
    [InlineData(false, null, false)]
    [InlineData(true, "Total across two series", false)]
    public async Task MetricDisclosureOnlyTargetsFullCardExplanations(bool compact, string? summary, bool disclosure)
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<SummaryMetricCard>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Title"] = "Memory", ["Value"] = "42 MB", ["Summary"] = summary, ["Compact"] = compact
                }));
            var html = rendered.ToHtmlString();
            Assert.Contains("42 MB", html);
            Assert.Equal(disclosure, html.Contains("metric-disclosure"));
            if (summary is not null) Assert.Contains(summary, html);
            if (!disclosure) return;

            Assert.Contains("aria-label=\"Memory 42 MB\"", html);
            Assert.Contains("aria-expanded=\"false\"", html);
            var target = html.Split("aria-controls=\"")[1].Split('"')[0];
            Assert.Contains($"<small id=\"{target}\"", html);
        });
    }

    [Fact]
    public async Task TableDisclosureDefersRowsAndClampsThePageWhenDataShrinks()
    {
        await Render(async renderer =>
        {
            ResourceTableDisclosure<int>? table = null;
            var renderedItems = new List<int>();
            RenderFragment content = builder =>
            {
                builder.OpenComponent<ResourceTableDisclosure<int>>(0);
                builder.AddAttribute(1, "Title", "Recent samples");
                builder.AddAttribute(2, "Items", Enumerable.Range(1, 41).ToArray());
                builder.AddAttribute(3, "Columns", (RenderFragment)(child => child.AddMarkupContent(0, "<th scope=\"col\">Value</th>")));
                builder.AddAttribute(4, "Cells", (RenderFragment<int>)(value => child =>
                {
                    renderedItems.Add(value);
                    child.AddMarkupContent(0, $"<td>{value}</td>");
                }));
                builder.AddComponentReferenceCapture(5, instance => table = (ResourceTableDisclosure<int>)instance);
                builder.CloseComponent();
            };
            var rendered = await renderer.RenderComponentAsync<ShellPanel>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["ChildContent"] = content }));
            Assert.Empty(renderedItems);
            Assert.Contains("aria-expanded=\"false\"", rendered.ToHtmlString());

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(ResourceTableDisclosure<int>);
            type.GetMethod("Toggle", flags)!.Invoke(table, null);
            await table!.SetParametersAsync(ParameterView.Empty);
            Assert.Equal(Enumerable.Range(1, 20), renderedItems);
            Assert.Contains("data-stack=\"narrow\"", rendered.ToHtmlString());

            renderedItems.Clear();
            var move = type.GetMethod("MovePage", flags)!;
            move.Invoke(table, [1]);
            move.Invoke(table, [1]);
            move.Invoke(table, [1]);
            await table.SetParametersAsync(ParameterView.Empty);
            Assert.Equal(new[] { 41 }, renderedItems);

            renderedItems.Clear();
            await table.SetParametersAsync(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["Items"] = new[] { 7, 8 } }));
            Assert.Equal(new[] { 7, 8 }, renderedItems);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResourceTableStackingIsOptInAndKeepsOneAccessibleCopyOfEachValue(bool stack)
    {
        await Render(async renderer =>
        {
            RenderFragment rows = builder =>
            {
                builder.AddMarkupContent(0, "<thead><tr><th scope=\"col\">Revision</th></tr></thead>");
                builder.OpenElement(1, "tbody");
                builder.OpenElement(2, "tr");
                builder.OpenComponent<ResourceTableCell>(3);
                builder.AddAttribute(4, "Label", "Revision");
                builder.AddAttribute(5, "ChildContent", (RenderFragment)(child => child.AddContent(0, "deployment-001")));
                builder.CloseComponent();
                builder.CloseElement();
                builder.CloseElement();
            };
            var rendered = await renderer.RenderComponentAsync<ResourceTable>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["StackOnNarrow"] = stack,
                    ["AriaLabel"] = "History",
                    ["ChildContent"] = rows
                }));
            var html = rendered.ToHtmlString();
            Assert.Equal(stack, html.Contains("data-stack=\"narrow\""));
            Assert.Contains("aria-label=\"History\"", html);
            Assert.Contains("<th scope=\"col\">Revision</th>", html);
            Assert.Contains("aria-hidden=\"true\">Revision</div>", html);
            Assert.Equal(2, html.Split("deployment-001").Length);
        });
    }

    [Fact]
    public async Task DeferredContentLoadsOnceAndRetainsLastSuccessOnRefreshFailure()
    {
        await Render(async renderer =>
        {
            DeferredPanelContent? panel = null;
            var calls = 0;
            var pending = new TaskCompletionSource();
            Task Load(CancellationToken token) => ++calls switch
            {
                1 => pending.Task.WaitAsync(token),
                2 or 4 => Task.CompletedTask,
                _ => Task.FromException(new InvalidOperationException("private data"))
            };
            RenderFragment content = builder =>
            {
                builder.OpenComponent<DeferredPanelContent>(0);
                builder.AddAttribute(1, "LoadAsync", (Func<CancellationToken, Task>)Load);
                builder.AddAttribute(2, "LoadingLabel", "Pending");
                builder.AddAttribute(3, "FailureLabel", "Unavailable");
                builder.AddAttribute(4, "ChildContent", (RenderFragment)(child => child.AddContent(0, "Results")));
                builder.AddComponentReferenceCapture(5, instance => panel = (DeferredPanelContent)instance);
                builder.CloseComponent();
            };
            var rendered = await renderer.RenderComponentAsync<ShellPanel>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["ChildContent"] = content }));
            Assert.Equal(0, calls);
            Assert.Contains("Pending", rendered.ToHtmlString());
            var loading = panel!.RefreshAsync();
            await panel.RefreshAsync();
            Assert.Equal(1, calls);
            pending.SetException(new InvalidOperationException("private data"));
            await loading;
            Assert.Contains("Unavailable", rendered.ToHtmlString());
            Assert.DoesNotContain("Results", rendered.ToHtmlString());
            Assert.DoesNotContain("private data", rendered.ToHtmlString());
            await panel.RefreshAsync();
            Assert.Contains("Results", rendered.ToHtmlString());
            await panel.RefreshAsync();
            Assert.Contains("Showing the last successful results", rendered.ToHtmlString());
            Assert.Contains("Results", rendered.ToHtmlString());
            await panel.RefreshAsync();
            Assert.DoesNotContain("Unavailable", rendered.ToHtmlString());
        });
    }

    private sealed record SelectedNode(string Id, string Label, string Type, string? DetailUrl)
        : CloudShell.Hosting.ResourceManager.IGraphNode;

    [Theory]
    [InlineData(null)]
    [InlineData("/resources/app%3Aprocessor")]
    public async Task MapSelectionKeepsFullNamesAndLinksOnlyAvailableDestinations(string? href)
    {
        await Render(async renderer =>
        {
            var node = new SelectedNode("app:processor", "regional-fulfillment-processor-26", "Worker", href);
            var rendered = await renderer.RenderComponentAsync<GraphSelection>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Node"] = node }));
            var html = rendered.ToHtmlString();
            Assert.Contains(node.Label, html);
            Assert.Contains(node.Type, html);
            Assert.Contains("aria-live=\"polite\"", html);
            if (href is null) Assert.DoesNotContain("fluent-anchor", html);
            else Assert.Contains($"href=\"{href}\"", html);
        });
    }

    [Fact]
    public async Task GraphNodesPreserveDistinctSuffixesAndFullAccessibleNames()
    {
        await Render(async renderer =>
        {
            const string label = "regional-fulfillment-processor-26";
            var rendered = await renderer.RenderComponentAsync<GraphNodeCard>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Label"] = label }));
            var html = System.Net.WebUtility.HtmlDecode(rendered.ToHtmlString());
            Assert.Contains($"aria-label=\"{label}\"", html);
            Assert.Contains("regional-ful…sor-26", html);
        });
    }

    [Fact]
    public async Task SourceDetailsStartCollapsedWithAccessibleLabelAndDefinitionList()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<ResourceDetailsDisclosure>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Title"] = "Source details",
                    ["ChildContent"] = (RenderFragment)(builder =>
                        builder.AddMarkupContent(0, "<dt>Service</dt><dd>Worker</dd>"))
                }));
            var html = rendered.ToHtmlString();
            Assert.Contains("<details", html);
            Assert.DoesNotContain(" open", html);
            Assert.Contains(">Source details</summary>", html);
            Assert.Contains("<dl", html);
            Assert.Contains("<dt>Service</dt><dd>Worker</dd>", html);
        });
    }

    [Fact]
    public async Task DashboardWidgetPrerenderDoesNotStartItsDataComponent()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<DashboardWidgetContent>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["ContentType"] = typeof(BrokenContent) }));
            Assert.Contains("Loading widget", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be displayed", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task TelemetryPrerenderShowsNavigationAndLocalIndicatorsWithoutFetchingData()
    {
        var calls = 0;
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<Telemetry>();
            var html = rendered.ToHtmlString();
            Assert.Contains("Workspace views", html);
            Assert.Contains("href=\"/logs\"", html);
            Assert.Contains("Loading telemetry summary", html);
            Assert.Contains("Loading services", html);
            Assert.DoesNotContain("No telemetry observed", html);
            Assert.Equal(0, calls);
        }, services =>
        {
            services.AddSingleton(Proxy<ICloudShellAuthorizationService>(() => true));
            services.AddSingleton(Proxy<ICoreShellRouteService>(() => throw new InvalidOperationException()));
            object Lookup() { calls++; throw new InvalidOperationException("Fetch must wait for interactive render"); }
            services.AddSingleton(Proxy<IResourceManager>(Lookup));
            services.AddSingleton(Proxy<ILogManager>(Lookup));
            services.AddSingleton(Proxy<ITraceManager>(Lookup));
            services.AddSingleton(Proxy<IMetricManager>(Lookup));
        });
    }

    [Fact]
    public async Task RenderingFailureIsLocalToItsPanelAndDoesNotLeakDetails()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<PanelPair>();
            var html = rendered.ToHtmlString();
            Assert.Contains("Healthy sibling", html);
            Assert.Contains("This panel could not be displayed", html);
            Assert.Contains("Retry panel", html);
            Assert.DoesNotContain("private provider diagnostics", html);
        });
    }

    private static async Task Render(Func<HtmlRenderer, Task> test, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJsRuntime>();
        configure?.Invoke(services);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }

    private static T Proxy<T>(Func<object> result) where T : class
    {
        var proxy = DispatchProxy.Create<T, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)proxy).Handler = (_, _) => result();
        return proxy;
    }

    public sealed class PanelPair : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ShellPanel>(0);
            builder.AddAttribute(1, "ChildContent", (RenderFragment)(child => child.AddContent(0, "Healthy sibling")));
            builder.CloseComponent();
            builder.OpenComponent<ShellPanel>(2);
            builder.AddAttribute(3, "ChildContent", (RenderFragment)(child =>
            {
                child.OpenComponent<BrokenContent>(0);
                child.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }

    public sealed class BrokenContent : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) => throw new InvalidOperationException("private provider diagnostics");
    }

    private sealed class PrerenderJsRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("No JavaScript during prerender.");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
