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
        Assert.Contains("resource-links", html);
        Assert.Contains("resource-link-details", html);
    }

    [Theory]
    [InlineData(1, "Readiness failed")]
    [InlineData(2, "2 failed checks")]
    public async Task HealthLinkSummarizesFailedChecksWithoutDisclosingProbeDetails(int failures, string label)
    {
        var checks = new ResourceHealthCheck[] { new("/ready", Name: "Readiness"), new("/live", Name: "Liveness") };
        var resource = Create("worker:1", ResourceState.Running) with { HealthChecks = checks };
        var results = checks.Select((check, index) => new ResourceHealthCheckResult(check,
            index < failures ? ResourceHealthStatus.Unhealthy : ResourceHealthStatus.Healthy,
            "Private diagnostic", new Uri("https://internal.example.test"))).ToArray();
        var context = Context(resource) with { Health = new Dictionary<string, ResourceHealthSummary>
        { [resource.Id] = new(resource.Id, ResourceHealthStatus.Unhealthy, DateTimeOffset.UtcNow, results) } };
        var html = await RenderAsync(context);
        Assert.Contains(label, html);
        Assert.Contains("href=\"/resources/worker%3A1/health\"", html);
        Assert.DoesNotContain("Private diagnostic", html);
        Assert.DoesNotContain("internal.example.test", html);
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
        Assert.DoesNotContain("/resources/network/health", html);
    }

    [Fact]
    public async Task HealthyRunningResourceDoesNotNeedAttention()
    {
        var html = await RenderAsync(Context(Create("worker", ResourceState.Running)));
        Assert.Contains("No resources need attention.", html);
        Assert.DoesNotContain("href=\"/resources/worker\"", html);
    }

    [Fact]
    public async Task ActiveFailureLinksToActivityWithoutPublishingTheEventMessage()
    {
        var resource = Create("worker:1", ResourceState.Stopped);
        var context = Context(resource) with { Failures = new Dictionary<string, ResourceFailureSignal>
        {
            [resource.Id] = new(ResourceFailureKind.Start, ResourceSignalSeverity.Error, "Diagnostic details", "start.failed", DateTimeOffset.UtcNow)
        } };
        var html = await RenderAsync(context);
        Assert.Contains("Failed to start", html);
        Assert.Contains("href=\"/resources/worker%3A1/activity\"", html);
        Assert.DoesNotContain("Diagnostic details", html);
    }

    [Fact]
    public async Task PassingProbeOnStoppedResourceExplainsTheMismatch()
    {
        var resource = Create("worker", ResourceState.Stopped) with { HealthChecks = [new("/health")] };
        var context = Context(resource) with { Health = new Dictionary<string, ResourceHealthSummary>
        { [resource.Id] = new(resource.Id, ResourceHealthStatus.Healthy, DateTimeOffset.UtcNow, []) } };
        var html = await RenderAsync(context);
        Assert.Contains("Health checks still passing", html);
        Assert.Contains("State: Stopped", html);
    }

    [Fact]
    public async Task IncompleteReadsNeverShowAnAllClear()
    {
        var context = Context(Create("worker", ResourceState.Running));
        foreach (var pending in new[] { context with { IsLoading = true }, context with { Error = "Internal details" },
                     context with { FailureHistoryUnavailable = true } })
        {
            var html = await RenderAsync(pending);
            Assert.DoesNotContain("No resources need attention.", html);
            Assert.DoesNotContain("Internal details", html);
            Assert.False(string.IsNullOrWhiteSpace(html));
        }
    }

    [Fact]
    public async Task UnhealthyResourcesComeBeforeWarningsAndOverflowIsPaged()
    {
        var api = Create("api", ResourceState.Running);
        var context = Context(api) with
        {
            Resources = [.. Enumerable.Range(1, 13).Select(i => Create($"worker-{i}", ResourceState.Degraded)), api],
            Health = new Dictionary<string, ResourceHealthSummary>
            { [api.Id] = new(api.Id, ResourceHealthStatus.Unhealthy, DateTimeOffset.UtcNow, []) }
        };
        var html = await RenderAsync(context);
        Assert.Contains("href=\"/resources/api\"", html);
        Assert.Contains("Next page", html);
        Assert.Contains("href=\"/resources/worker-3\"", html);
        Assert.DoesNotContain("href=\"/resources/worker-4\"", html);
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
