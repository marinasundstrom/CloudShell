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
    [Theory]
    [InlineData(true, 1, true)]
    [InlineData(true, 0, false)]
    [InlineData(true, 2, false)]
    [InlineData(false, 1, false)]
    public async Task OnlyAnIsolatedFailureOpensInResourceHealth(bool resourceView, int failures, bool opens)
    {
        ResourceHealthCheck[] checks = [new("/live", Name: "Liveness"), new("/ready", Name: "Readiness")];
        var results = checks.Select((check, index) => new ResourceHealthCheckResult(check,
            index >= checks.Length - failures ? ResourceHealthStatus.Unhealthy : ResourceHealthStatus.Healthy,
            "Result", null)).ToArray();
        var html = await Render(checks, results, resourceView);
        var items = html.Split("<fluent-accordion-item").Skip(1).Select(item => item.Split('>')[0]).ToArray();
        Assert.Equal(2, items.Length);
        Assert.Equal(opens, items[0].Contains(" expanded", StringComparison.Ordinal));
        Assert.DoesNotContain(" expanded", items[1]);
        if (opens) Assert.True(html.IndexOf("Readiness", StringComparison.Ordinal) < html.IndexOf("Liveness", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ScopeObservationsPrioritizeFailuresAndCountAllPages()
    {
        var check = new ResourceHealthCheck("/ready", Name: "Readiness");
        var observations = Enumerable.Range(1, 12).Select(index => new ResourceHealthScopeObservation(
            $"replica-{index:00}", "runtime", index switch
            {
                12 => ResourceHealthStatus.Unhealthy,
                11 => ResourceHealthStatus.Unknown,
                _ => ResourceHealthStatus.Healthy
            }, $"Observation {index:00}", DisplayName: $"Worker {index:00}",
            Attributes: new Dictionary<string, string> { ["provider"] = "private metadata" })).ToArray();
        var html = await Render([check], [new(check, ResourceHealthStatus.Unhealthy, "Check failed", null,
            Observations: observations)]);
        Assert.Contains("1 Unhealthy", html);
        Assert.Contains("1 Unknown", html);
        Assert.Contains("10 Healthy", html);
        Assert.Contains("Search observations", html);
        Assert.Contains("Next observations", html);
        Assert.Contains("replica-12", html);
        Assert.Contains("Worker 12", html);
        Assert.Contains("Observation 11", html);
        Assert.Contains("Observation 01", html);
        Assert.True(html.IndexOf("Observation 12", StringComparison.Ordinal) < html.IndexOf("Observation 11", StringComparison.Ordinal));
        Assert.True(html.IndexOf("Observation 11", StringComparison.Ordinal) < html.IndexOf("Observation 01", StringComparison.Ordinal));
        Assert.DoesNotContain("Observation 04", html);
        Assert.DoesNotContain("private metadata", html);
    }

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

    [Fact]
    public async Task NativeProbeMatchesDeserializedResultWithoutInventingHttpConfiguration()
    {
        var check = new ResourceHealthCheck(new ResourceProbeSource("provider.runtime", Metadata:
            new Dictionary<string, string> { ["scope"] = "worker" }), name: "Runtime readiness");
        var returnedCheck = System.Text.Json.JsonSerializer.Deserialize<ResourceHealthCheck>(
            System.Text.Json.JsonSerializer.Serialize(check))!;
        Assert.NotEqual(check, returnedCheck);
        var healthy = new ResourceHealthCheck("/health", Name: "A healthy check");
        var html = await Render([healthy, check],
        [
            new(healthy, ResourceHealthStatus.Healthy, "Ready", null),
            new(returnedCheck, ResourceHealthStatus.Unhealthy, "Worker unavailable", null)
        ]);
        Assert.True(html.IndexOf("Runtime readiness", StringComparison.Ordinal) < html.IndexOf("A healthy check", StringComparison.Ordinal));
        Assert.Contains("Worker unavailable", html);
        Assert.Contains("provider.runtime", html);
        Assert.DoesNotContain("No result yet", html);
        var nativeHtml = await Render([check], [new(returnedCheck, ResourceHealthStatus.Unhealthy, "Worker unavailable", null)]);
        Assert.DoesNotContain("Default endpoint", nativeHtml);
        Assert.DoesNotContain(">Path<", nativeHtml);
        Assert.DoesNotContain(">Timeout<", nativeHtml);
    }

    [Fact]
    public async Task HttpProbeUsesEffectiveSourceInsteadOfLegacyFields()
    {
        var check = new ResourceHealthCheck("/legacy", EndpointName: "legacy-endpoint",
            Source: ResourceProbeSource.ForHttp("/actual", "actual-endpoint", TimeSpan.FromSeconds(7)));
        var html = await Render([check], []);
        Assert.Contains("/actual", html);
        Assert.Contains("actual-endpoint", html);
        Assert.Contains("7s", html);
        Assert.DoesNotContain("/legacy", html);
        Assert.DoesNotContain("legacy-endpoint", html);
    }

    private static async Task<string> Render(IReadOnlyList<ResourceHealthCheck> checks, IReadOnlyList<ResourceHealthCheckResult> results, bool expandSingleFailure = false)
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
                new Dictionary<string, object?> { ["Checks"] = checks, ["Results"] = results, ["ExpandSingleFailure"] = expandSingleFailure }));
            return rendered.ToHtmlString();
        });
    }

    private sealed class PrerenderJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("Prerender");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
