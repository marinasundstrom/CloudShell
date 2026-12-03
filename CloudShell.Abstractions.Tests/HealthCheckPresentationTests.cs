using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.ResourceManager;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class HealthCheckPresentationTests
{
    [Fact]
    public async Task FailingChecksAppearBeforeHealthyChecksWithDetailsAvailable()
    {
        var healthy = new ResourceHealthCheck("/live", Name: "A healthy check");
        var failed = new ResourceHealthCheck("/ready", Name: "Z failing check", IntervalSeconds: 30);
        var html = await Render([healthy, failed],
        [
            new(healthy, ResourceHealthStatus.Healthy, "Ready", null),
            new(failed, ResourceHealthStatus.Unhealthy, "Dependency unavailable", new Uri("https://example.test/ready"),
                Observations: [new("replica-2", "runtime", ResourceHealthStatus.Unhealthy, "Process exited")])
        ]);
        Assert.True(html.IndexOf("Z failing check", StringComparison.Ordinal) < html.IndexOf("A healthy check", StringComparison.Ordinal));
        Assert.Contains("Dependency unavailable", html);
        Assert.Contains("https://example.test/ready", html);
        Assert.Contains("replica-2", html);
        Assert.Contains("Process exited", html);
        Assert.Contains("Every 30s", html);
    }

    [Fact]
    public async Task UnassessedCheckDoesNotClaimToBeHealthy()
    {
        var html = await Render([new("/health", Name: "Pending check")], []);
        Assert.Contains("Not checked", html);
        Assert.Contains("No result yet", html);
        Assert.DoesNotContain(">Healthy<", html);
    }

    private static async Task<string> Render(IReadOnlyList<ResourceHealthCheck> checks, IReadOnlyList<ResourceHealthCheckResult> results)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJs>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync<ResourceHealthCheckList>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["Checks"] = checks, ["Results"] = results }));
            return rendered.ToHtmlString();
        });
    }

    private sealed class PrerenderJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("Prerender");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
