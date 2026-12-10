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

    private static Resource CreateResource(IReadOnlyList<ResourceEndpointNetworkMapping> mappings) =>
        new("app", "App", "Application", "Test", "local", ResourceState.Running,
            [new("http", "http", TargetPort: 5174)], "1", DateTimeOffset.UnixEpoch, [],
            EndpointNetworkMappings: mappings);

    private static async Task<string> Render(Resource resource, bool compact)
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
                new Dictionary<string, object?> { ["Resource"] = resource, ["Compact"] = compact }));
            return rendered.ToHtmlString();
        });
    }

    private sealed class PrerenderJsRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("No JavaScript during prerender.");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
