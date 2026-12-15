using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using CloudShell.EventBroker.Client;
using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Shell;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.Providers.UI.EventBroker.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Sample.Tests;

public sealed class EventBrokerStreamsRenderingTests
{
    private sealed class PrerenderJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("Prerender");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }

    [Theory]
    [InlineData(true, "Stream access is not available with this host authentication setup.")]
    [InlineData(false, "You do not have Event Broker read access for this resource.")]
    public async Task MissingTokenIssuerDoesNotCrashPaneOrBypassPermissionCheck(bool allowed, string message)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJs>();
        services.AddSingleton(Options.Create(new CloudShellAuthenticationOptions { Enabled = true }));
        services.AddSingleton<ICloudShellAuthorizationService>(new Authorization(allowed));
        services.AddSingleton(DispatchProxy.Create<IResourceManager, ResourceManagerProxy>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync<EventBrokerStreams>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(EventBrokerStreams.ResourceId)] = "broker" }));
            return rendered.ToHtmlString();
        });
        Assert.Contains(message, html);
        Assert.Contains("href=\"https://broker.example.test\"", html);
        Assert.DoesNotContain("0 retained streams", html);
        Assert.DoesNotContain("<th>Event format</th>", html);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    public async Task StreamInventoryUsesDirectBrokerAccessOnlyOutsideRoutedHosts(bool signInEnabled, bool hasIssuer, bool routed)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var endpoint = builder.Build();
        const string longName = "production/orders/international-fulfillment-and-returns";
        var timestamp = new DateTimeOffset(2026, 12, 3, 10, 30, 0, TimeSpan.Zero);
        var requests = 0;
        var receivedBearer = false;
        endpoint.MapGet("/api/events/brokers/broker/streams", (Microsoft.AspNetCore.Http.HttpRequest request) =>
        {
            Interlocked.Increment(ref requests);
            receivedBearer = request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.Ordinal);
            return new[]
            {
                new EventBrokerStreamSummary(longName, 12345, 12349, timestamp),
                new EventBrokerStreamSummary("device-checkins", 4, 4, timestamp)
            };
        });
        await endpoint.StartAsync();
        try
        {
            var address = endpoint.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.Single();
            var services = new ServiceCollection();
            services.AddLogging();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJs>();
            services.AddSingleton(Options.Create(new CloudShellAuthenticationOptions { Enabled = signInEnabled }));
            services.AddSingleton<ICloudShellAuthorizationService>(new Authorization(true));
            if (routed)
                services.AddSingleton(DispatchProxy.Create<ICloudShellEnvironmentBinding, ResourceManagerProxy>());
            if (hasIssuer)
                services.AddSingleton<BuiltInAuthorityTokenService>();
            var manager = DispatchProxy.Create<IResourceManager, ResourceManagerProxy>();
            ((ResourceManagerProxy)(object)manager).Endpoint = address;
            services.AddSingleton(manager);
            await using var provider = services.BuildServiceProvider();
            await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
            var html = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var rendered = await renderer.RenderComponentAsync<EventBrokerStreams>(ParameterView.FromDictionary(
                    new Dictionary<string, object?> { [nameof(EventBrokerStreams.ResourceId)] = "broker" }));
                return rendered.ToHtmlString();
            });
            if (routed)
            {
                Assert.Equal(0, requests);
                Assert.Contains("Stream inventory is unavailable for routed environments.", html);
                Assert.DoesNotContain(longName, html);
                return;
            }
            Assert.Equal(hasIssuer, receivedBearer);
            Assert.Contains("aria-label=\"Protocols\"", html);
            Assert.Contains("aria-label=\"Streams\"", html);
            Assert.Contains($"href=\"{address}\"", html);
            Assert.Equal(2, html.Split("data-stack=\"narrow\"").Length - 1);
            foreach (var label in new[] { "Name", "Protocol", "Endpoint", "Stream", "Events", "Last sequence", "Last event" })
            {
                Assert.Matches($"<th scope=\"col\"[^>]*>{label}</th>", html);
                Assert.Contains($"aria-hidden=\"true\">{label}</div>", html);
            }
            Assert.Contains(longName, html);
            Assert.Contains("device-checkins", html);
            Assert.Contains("2 retained streams", html);
            Assert.Contains(12345.ToString("N0"), System.Net.WebUtility.HtmlDecode(html));
            Assert.Contains(timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), html);
            Assert.DoesNotContain("Streams unavailable", html);
            Assert.DoesNotContain("No retained events", html);
        }
        finally
        {
            await endpoint.StopAsync();
        }
    }

    public class ResourceManagerProxy : DispatchProxy
    {
        public string Endpoint { get; set; } = "https://broker.example.test";
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "get_DisplayName") return "Test";
            if (targetMethod?.Name != nameof(IResourceManager.GetResourceAsync))
                throw new NotSupportedException(targetMethod?.Name);
            Resource resource = new("broker", "Broker", "Event Broker", "event.broker", "local", null,
                [new ResourceEndpoint("http", "http")], "1", DateTimeOffset.UtcNow, [],
                EndpointNetworkMappings: [new ResourceEndpointNetworkMapping("http", "http",
                    new ResourceEndpointReference("broker", "http"), Endpoint)]);
            return Task.FromResult<Resource?>(resource);
        }
    }

    private sealed class Authorization(bool allowed) : ICloudShellAuthorizationService
    {
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) => allowed;
        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => allowed;
        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) => allowed;
    }
}
