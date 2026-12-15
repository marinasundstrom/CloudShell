using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Operations;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceEndpointLinksTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShowsLocalAndTunnelLinksWithoutDuplicatingObservations(bool compact)
    {
        var local = ResourceEndpointNetworkMapping.ForEndpoint("app", "http", "http://localhost:5174");
        var tunnel = local with { Id = "tunnel", Address = "https://sample.devtunnels.ms", Exposure = ResourceExposureScope.Public };
        var html = await Render(CreateResource([local, tunnel, tunnel]), compact);
        Assert.Contains("href=\"http://localhost:5174\"", html);
        Assert.Equal(1, html.Split("href=\"https://sample.devtunnels.ms\"").Length - 1);
        Assert.Contains("Local", html);
        Assert.Contains("Public", html);
        Assert.Contains("Copy endpoint", html);
        Assert.Contains("noopener noreferrer", html);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddressesHaveIndividualCopyFeedbackAndOnlyWebAddressesNavigate(bool compact)
    {
        const string web = "https://warehouse.example.test/fulfillment/orders?region=west&mode=batch";
        const string queue = "amqp://broker.example.test:5672/orders";
        var html = await Render(CreateResource([
            ResourceEndpointNetworkMapping.ForEndpoint("app", "http", web),
            ResourceEndpointNetworkMapping.ForEndpoint("app", "messages", queue)
        ]), compact);

        Assert.Equal(2, html.Split("role=\"status\"").Length - 1);
        Assert.Contains("Copy endpoint " + web.Replace("&", "&amp;"), html);
        Assert.Contains("Copy endpoint " + queue, html);
        Assert.DoesNotContain("href=\"amqp:", html);
        Assert.Contains("target=\"_blank\"", html);
        Assert.DoesNotContain("endpoint-link-row truncate", html);
    }

    [Theory]
    [InlineData("https://warehouse.example.test:443", true)]
    [InlineData("amqp://[::1]:5672", false)]
    public async Task WidgetShortensOnlyThePathAndPreservesTheFullTarget(string authority, bool navigates)
    {
        var address = authority + "/orders/fulfillment/international/awaiting-dispatch?region=east";
        var resource = CreateResource([ResourceEndpointNetworkMapping.ForEndpoint("app", "http", address)]);
        var html = System.Net.WebUtility.HtmlDecode(await Render(resource, false));
        Assert.Contains(authority + "/…", html);
        Assert.Contains("Show full address", html);
        Assert.Contains("Copy endpoint " + address, html);
        Assert.Equal(navigates, html.Contains($"href=\"{address}\""));
        var inventory = await Render(resource, true);
        Assert.Contains("Show full address", inventory);
        Assert.Contains(address, inventory);
    }

    [Fact]
    public async Task WidgetDistinguishesRoutesAcrossPagesAndKeepsAmbiguousQueriesVisible()
    {
        const string prefix = "https://routes.example.test/api/warehouse/international/fulfillment/";
        var paths = new[] { "orders", "returns", "report?region=west", "report?region=east" };
        var resource = CreateResource(paths.Select(path =>
            ResourceEndpointNetworkMapping.ForEndpoint("app", "http", prefix + path)).ToArray());
        var html = System.Net.WebUtility.HtmlDecode(await Render(resource, false));
        Assert.Contains("https://routes.example.test/…/orders", html);
        Assert.Contains("https://routes.example.test/…/returns", html);
        Assert.Contains($"href=\"{prefix}orders\"", html);
        Assert.Contains("Copy endpoint " + prefix + "returns", html);
        Assert.Contains($">{prefix}report?region=west<", html);
        Assert.DoesNotContain("…/report", html);
        Assert.DoesNotContain("region=east", html);
        Assert.Contains("Next endpoints", html);
    }

    [Fact]
    public async Task InventoryDistinguishesRoutesOnDifferentPagesAndPreservesFullTargets()
    {
        const string prefix = "https://routes.example.test/api/warehouse/international/fulfillment/";
        var paths = new[] { "orders", "returns", "shipments" };
        var resource = CreateResource(paths.Select(path =>
            ResourceEndpointNetworkMapping.ForEndpoint("app", "http", prefix + path)).ToArray());
        var html = System.Net.WebUtility.HtmlDecode(await Render(resource, true));
        foreach (var path in paths.Take(2))
        {
            Assert.Contains("https://routes.example.test/…/" + path, html);
            Assert.Contains($"href=\"{prefix}{path}\"", html);
            Assert.Contains("Copy endpoint " + prefix + path, html);
        }
        Assert.DoesNotContain("shipments", html);
        Assert.Contains("Next endpoints", html);
    }

    [Fact]
    public async Task WidgetKeepsAnEntireLongHostVisibleWithoutAPathToggle()
    {
        const string address = "https://international-warehouse-fulfillment.region.example.test:8443";
        var html = await Render(CreateResource([ResourceEndpointNetworkMapping.ForEndpoint("app", "http", address)]), false);
        Assert.Contains(address, html);
        Assert.DoesNotContain("Show full address", html);
    }

    [Fact]
    public async Task CompactRowsKeepEachMappingLabelWithItsOwnAddressAndCopyAction()
    {
        var resource = CreateResource([
            ResourceEndpointNetworkMapping.ForEndpoint("app", "orders", "https://orders.example.test", ResourceExposureScope.Public),
            ResourceEndpointNetworkMapping.ForEndpoint("app", "events", "amqp://events.example.test", ResourceExposureScope.Private)
        ]);
        var rows = (await Render(resource, true)).Split("class=\"endpoint-link-row").Skip(1).ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Contains("orders", rows[0]);
        Assert.Contains("Public", rows[0]);
        Assert.Contains("Copy endpoint https://orders.example.test", rows[0]);
        Assert.DoesNotContain("Private", rows[0]);
        Assert.Contains("events", rows[1]);
        Assert.Contains("Private", rows[1]);
        Assert.Contains("Copy endpoint amqp://events.example.test", rows[1]);
    }

    [Fact]
    public async Task WithdrawnTunnelIsNotDisplayedAndUnsafeSchemesAreNotLinks()
    {
        var mapping = ResourceEndpointNetworkMapping.ForEndpoint("app", "http", "javascript:alert(1)");
        var html = await Render(CreateResource([mapping]), false);
        Assert.DoesNotContain("href=\"javascript:", html);
        Assert.DoesNotContain("devtunnels.ms", html);
        var unresolved = await Render(CreateResource([]), false);
        Assert.Contains("Not resolved", unresolved);
    }

    [Fact]
    public async Task NamesTunnelOwnerAndTargetAndKeepsStoppedMappingsVisible()
    {
        var mapping = ResourceEndpointNetworkMapping.ForEndpoint("app", "http", "https://sample.devtunnels.ms") with
            { NetworkResourceId = "tunnel", SourceEndpointName = "public", Exposure = ResourceExposureScope.Public };
        var app = CreateResource([mapping]);
        var tunnel = app with { Id = "tunnel", Name = "Remote access", Capabilities = [new("networking.developmentTunnel")],
            Endpoints = [ResourceEndpoint.Contract("public", "https", ResourceExposureScope.Public)],
            EndpointMappings = [new("mapping", "Public", new("tunnel", "public"), new("app", "http"), "tunnel", "tunnel")] };
        var html = await Render(app, false, [app, tunnel]);
        Assert.Contains("Via", html);
        Assert.Contains("Remote access", html);
        Assert.Contains("Sign-in required", html);
        html = await Render(tunnel, false, [app, tunnel]);
        Assert.Contains("App", html);
        Assert.DoesNotContain("Not forwarding", html);
        html = await Render(tunnel with { EndpointNetworkMappings = [] }, false, [app, tunnel]);
        Assert.Contains("Not forwarding", html);
        Assert.Contains("App", html);
        Assert.DoesNotContain("href=\"https://sample.devtunnels.ms", html);
    }

    [Fact]
    public async Task LargeAddressSetsPageInPairsInInventoryAndThreesInWidgets()
    {
        var addresses = Enumerable.Range(1, 7).Select(i =>
            ResourceEndpointNetworkMapping.ForEndpoint("app", "http", $"https://entry-{i}.example.test")).ToArray();
        var resource = CreateResource(addresses);
        var inventory = await Render(resource, true);
        Assert.Contains("Next endpoints", inventory);
        Assert.Contains("entry-2.example.test", inventory);
        Assert.DoesNotContain("entry-3.example.test", inventory);
        var widget = await Render(resource, false);
        Assert.Contains("Next endpoints", widget);
        Assert.Contains("entry-3.example.test", widget);
        Assert.DoesNotContain("entry-4.example.test", widget);
    }

    [Fact]
    public async Task ForwardingOnePortDoesNotHideAnotherUnresolvedSourceNamedLikeTheTarget()
    {
        var address = ResourceEndpointNetworkMapping.ForEndpoint("app", "http", "https://public.example.test") with
            { SourceEndpointName = "public", NetworkResourceId = "tunnel" };
        var tunnel = CreateResource([address]) with
        {
            Id = "tunnel",
            Capabilities = [new("networking.developmentTunnel")],
            Endpoints = [new("public", "https"), new("http", "http")]
        };
        var html = await Render(tunnel, false);
        Assert.Contains("Not forwarding", html);
        Assert.Contains(">http</strong>", html);
        Assert.DoesNotContain(">public</strong>", html);
    }

    [Fact]
    public async Task DistinctForwardingSourcesRemainVisibleWhenTheirTargetAndAddressMatch()
    {
        var address = ResourceEndpointNetworkMapping.ForEndpoint("app", "http", "https://public.example.test");
        var html = await Render(CreateResource([
            address with { SourceEndpointName = "external" },
            address with { SourceEndpointName = "internal" }
        ]) with { Id = "network", Endpoints = [] }, true);
        Assert.Contains("external", html);
        Assert.Contains("internal", html);
    }

    private static Resource CreateResource(IReadOnlyList<ResourceEndpointNetworkMapping> mappings) =>
        new("app", "App", "Application", "Test", "local", ResourceState.Running,
            [new("http", "http", TargetPort: 5174)], "1", DateTimeOffset.UnixEpoch, [],
            EndpointNetworkMappings: mappings);

    private static async Task<string> Render(Resource resource, bool compact, IReadOnlyList<Resource>? resources = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJsRuntime>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync<ResourceEndpointLinks>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["Resource"] = resource, ["Compact"] = compact, ["Resources"] = resources ?? [] }));
            return rendered.ToHtmlString();
        });
    }

    private sealed class PrerenderJsRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("No JavaScript during prerender.");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
