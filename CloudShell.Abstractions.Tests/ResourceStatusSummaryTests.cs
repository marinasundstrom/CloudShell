using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.ResourceManager;
using CloudShell.Hosting.ResourceManager;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceStatusSummaryTests
{
    [Theory]
    [InlineData("Starting")]
    [InlineData("Stopping")]
    [InlineData("Restarting")]
    [InlineData("Pausing")]
    public async Task WorkspaceProgressOverridesLastObservedState(string progress)
    {
        var html = await Render(ResourceState.Stopped, progress);
        Assert.Contains($">{progress}</strong>", html);
        Assert.Contains($"State: {progress}", html);
        Assert.Contains("state-progress-indicator", html);
        Assert.DoesNotContain(">Stopped</strong>", html);
    }

    [Fact]
    public async Task CompletedOperationShowsObservedStateAgain()
    {
        var html = await Render(ResourceState.Running, null);
        Assert.Contains(">Running</strong>", html);
        Assert.DoesNotContain("state-progress-indicator", html);
    }

    [Fact]
    public async Task ResourceWithoutLifecycleRemainsWithoutStatus()
    {
        Assert.DoesNotContain("resource-status-row", await Render(null, null));
    }

    [Fact]
    public async Task ExplicitProgressRemainsSupported()
    {
        var html = await Render(ResourceState.Stopped, null, "Starting");
        Assert.Contains(">Starting</strong>", html);
        Assert.Contains("state-progress-indicator", html);
    }

    private static async Task<string> Render(ResourceState? state, string? progress, string? explicitProgress = null)
    {
        var resource = new Resource("app", "App", "Test", "Test", "local", state, [], "1",
            DateTimeOffset.UnixEpoch, []);
        var context = new OperationsWorkspaceContext([resource], resource, resource.Id, false, null, null, r => r.Name)
        {
            GetLifecycleProgressLabel = r => r.Id == resource.Id ? progress : null
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJsRuntime>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            RenderFragment content = builder =>
            {
                builder.OpenComponent<ResourceStatusSummary>(0);
                builder.AddAttribute(1, "Resource", resource);
                builder.AddAttribute(2, "LifecycleProgressLabel", explicitProgress);
                builder.CloseComponent();
            };
            var rendered = await renderer.RenderComponentAsync<CascadingValue<OperationsWorkspaceContext>>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Value"] = context,
                    ["ChildContent"] = content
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
