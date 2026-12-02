using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Hosting.Components.Pages.Resources;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class MonitoringPrerenderTests
{
    [Fact]
    public async Task StaticMonitoringRender_LoadsSnapshotWithoutStartingBackgroundPolling()
    {
        var monitoring = new RecordingMonitoringManager();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJsRuntime>();
        services.AddSingleton<IResourceMonitoringManager>(monitoring);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync<GeneratedResourceMonitoring>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "test:container" }));
            Assert.Contains("No metrics available", rendered.ToHtmlString());
        });

        // Keep the prerendered component alive past its five-second refresh interval.
        // Static HTTP rendering must not start a second provider read.
        var repeatedRead = await Task.WhenAny(monitoring.SecondRead.Task, Task.Delay(TimeSpan.FromSeconds(6)));
        Assert.NotSame(monitoring.SecondRead.Task, repeatedRead);
        Assert.Equal(1, monitoring.Reads);
    }

    private sealed class RecordingMonitoringManager : IResourceMonitoringManager
    {
        public int Reads;
        public TaskCompletionSource SecondRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<bool> HasResourceMonitoringAsync(string resourceId, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<ResourceMonitoringSnapshot?> GetResourceMonitoringAsync(string resourceId, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref Reads) > 1) SecondRead.TrySetResult();
            return Task.FromResult<ResourceMonitoringSnapshot?>(new(resourceId, "Test", DateTimeOffset.UtcNow, []));
        }
    }

    private sealed class PrerenderJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new InvalidOperationException("JavaScript is unavailable during prerendering.");
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException("JavaScript is unavailable during prerendering.");
    }
}
