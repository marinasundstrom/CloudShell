using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Pages.Resources;
using CloudShell.Hosting.ResourceManager;
using CoreShell;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceMonitoringLoadingTests
{
    [Fact]
    public async Task InitialFailureStaysLocalAndCanBeRetried()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedMonitoring>(Parameters());
            Assert.Contains("Loading resource monitoring", rendered.ToHtmlString());
            Assert.DoesNotContain("Monitoring unavailable", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await rendered.QuiescenceTask;
            Assert.Contains("Resource monitoring could not be loaded", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters());
            Assert.Contains("Resource metrics", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task RefreshFailureKeepsSnapshotAndCoalescesPendingReads()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedMonitoring>(Parameters());
            Assert.Contains("Stored values", rendered.ToHtmlString());
            var pending = new TaskCompletionSource();
            state.Read = () => pending.Task;
            var refresh = state.Component!.SetParametersAsync(Parameters());
            await state.Component.SetParametersAsync(Parameters());
            Assert.Equal(2, state.Reads);
            Assert.Contains("Refreshing Monitoring", rendered.ToHtmlString());
            Assert.Contains("Stored values", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await refresh;
            Assert.Contains("Stored values", rendered.ToHtmlString());
            Assert.Contains("could not be loaded", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task OldResponseCannotReplaceNewResourceSnapshot()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedMonitoring>(Parameters());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters("other"));
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Equal("other", ((ResourceMonitoringSnapshot)state.Component.GetSnapshot()!).ResourceId);
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmptyAndUnavailableSnapshotsHaveDistinctMessages(bool unavailable)
    {
        var state = new Capture { Unavailable = unavailable, Empty = true };
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedMonitoring>(Parameters());
            Assert.Contains(unavailable ? "Monitoring unavailable" : "No metrics available", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task DisposalIgnoresPendingResponse()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedMonitoring>(Parameters());
            state.Component!.Dispose();
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Null(state.Component.GetSnapshot());
        });
    }

    [Fact]
    public async Task PausedAutoRefreshKeepsSnapshotButAllowsManualRefreshAndResourceChanges()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedMonitoring>(Parameters());
            state.Component!.Pause();
            await state.Component.SetParametersAsync(Parameters());
            Assert.Equal(1, state.Reads);
            Assert.Contains("Stored values", rendered.ToHtmlString());
            await state.Component.Refresh();
            Assert.Equal(2, state.Reads);
            await state.Component.SetParametersAsync(Parameters("other"));
            Assert.Equal("other", ((ResourceMonitoringSnapshot)state.Component.GetSnapshot()!).ResourceId);
            Assert.Equal(3, state.Reads);
        });
    }

    private static ParameterView Parameters(string id = "store") => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = id });
    private static async Task Render(Capture state, Func<HtmlRenderer, Task> test)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(state);
        var manager = DispatchProxy.Create<IResourceMonitoringManager, ManagerProxy>();
        ((ManagerProxy)(object)manager).State = state;
        services.AddSingleton(manager);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }
    public sealed class CapturedMonitoring : GeneratedResourceMonitoring
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public void Pause() => typeof(GeneratedResourceMonitoring).GetProperty("AutoRefresh", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(this, false);
        public Task Refresh() => (Task)typeof(GeneratedResourceMonitoring).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(this, null)!;
        public object? GetSnapshot() => typeof(GeneratedResourceMonitoring).GetProperty("Snapshot", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(this);
    }
    public sealed class Capture
    {
        public CapturedMonitoring? Component;
        public Func<Task> Read = () => Task.CompletedTask;
        public int Reads;
        public bool Unavailable;
        public bool Empty;
        public async Task<ResourceMonitoringSnapshot?> Get(string id)
        {
            Reads++;
            await Read();
            return Unavailable ? null : new ResourceMonitoringSnapshot(id, "test", DateTimeOffset.UtcNow,
                Empty ? [] : [new("values.count", 2, "count", DateTimeOffset.UtcNow, "Stored values")]);
        }
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture State = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceMonitoringAsync" => State.Get((string)args![0]!),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
