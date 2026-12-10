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

public sealed class AttentionWidgetTests
{
    [Fact]
    public async Task RunningResourceShowsUnhealthyReasonAlongsideLifecycle()
    {
        var resource = Create("worker", ResourceState.Running);
        var context = Context(resource) with { Health = new Dictionary<string, ResourceHealthSummary>
        { [resource.Id] = new(resource.Id, ResourceHealthStatus.Unhealthy, DateTimeOffset.UtcNow, []) } };
        var html = await RenderAsync(context);
        Assert.Contains("Health: Unhealthy", html);
        Assert.Contains("State: Running", html);
        Assert.Contains("href=\"/resources/worker\"", html);
        Assert.Contains("resource-list-item", html);
    }

    [Theory]
    [InlineData(ResourceState.Degraded)]
    [InlineData(ResourceState.Unknown)]
    public async Task LifecycleIssuesRemainVisibleWithoutHealth(ResourceState state)
    {
        var html = await RenderAsync(Context(Create("worker", state)));
        Assert.Contains($"State: {state}", html);
        Assert.DoesNotContain("Health: Unhealthy", html);
    }

    [Fact]
    public async Task UnhealthyResourceWithoutLifecycleDoesNotInventAState()
    {
        var resource = Create("network", null);
        var context = Context(resource) with { Health = new Dictionary<string, ResourceHealthSummary>
        { [resource.Id] = new(resource.Id, ResourceHealthStatus.Unhealthy, DateTimeOffset.UtcNow, []) } };
        var html = await RenderAsync(context);
        Assert.Contains("Health: Unhealthy", html);
        Assert.DoesNotContain("State:", html);
    }

    [Fact]
    public async Task HealthyRunningResourceDoesNotNeedAttention()
    {
        var html = await RenderAsync(Context(Create("worker", ResourceState.Running)));
        Assert.Contains("No unhealthy, degraded, or unknown resource states reported.", html);
        Assert.DoesNotContain("href=\"/resources/worker\"", html);
    }

    private static Resource Create(string id, ResourceState? state) => new(id, id, "Application", "Test", "local", state,
        [], "1", DateTimeOffset.UnixEpoch, []);
    private static OperationsWorkspaceContext Context(Resource resource) => new([resource], null, null, false, null, null, r => r.Name);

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
                    ["ChildContent"] = (RenderFragment)(builder => { builder.OpenComponent<AttentionWidget>(0); builder.CloseComponent(); })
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
