using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.Providers.UI.EventBroker.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CloudShell.Sample.Tests;

public sealed class EventBrokerStreamsRenderingTests
{
    [Theory]
    [InlineData(true, "Stream access is not available with this host authentication setup.")]
    [InlineData(false, "You do not have Event Broker read access for this resource.")]
    public async Task MissingTokenIssuerDoesNotCrashPaneOrBypassPermissionCheck(bool allowed, string message)
    {
        var services = new ServiceCollection();
        services.AddLogging();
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

    public class ResourceManagerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IResourceManager.GetResourceAsync))
                throw new NotSupportedException(targetMethod?.Name);
            Resource resource = new("broker", "Broker", "Event Broker", "event.broker", "local", null,
                [new ResourceEndpoint("http", "http")], "1", DateTimeOffset.UtcNow, [],
                EndpointNetworkMappings: [new ResourceEndpointNetworkMapping("http", "http",
                    new ResourceEndpointReference("broker", "http"), "https://broker.example.test")]);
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
