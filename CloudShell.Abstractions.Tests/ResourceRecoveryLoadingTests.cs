using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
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

public sealed class ResourceRecoveryLoadingTests
{
    [Fact]
    public async Task InitialFailureStaysLocalAndCanBeRetried()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedRecovery>(Parameters());
            Assert.Contains("Loading recovery status", rendered.ToHtmlString());
            Assert.DoesNotContain("Resource unavailable", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await rendered.QuiescenceTask;
            Assert.Contains("Recovery status could not be loaded", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters());
            Assert.Contains("Recovery summary", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task RefreshFailureKeepsSnapshotAndCoalescesPendingReads()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedRecovery>(Parameters());
            Assert.Contains("read-test", rendered.ToHtmlString());
            var pending = new TaskCompletionSource();
            state.Read = () => pending.Task;
            var refresh = state.Component!.SetParametersAsync(Parameters());
            await state.Component.SetParametersAsync(Parameters());
            Assert.Equal(2, state.Reads);
            Assert.Contains("Refreshing Recovery", rendered.ToHtmlString());
            Assert.Contains("read-test", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await refresh;
            Assert.Contains("read-test", rendered.ToHtmlString());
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
            var rendered = renderer.BeginRenderingComponent<CapturedRecovery>(Parameters());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters("other"));
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Equal("other", ((Resource)state.Component.GetResource()!).Id);
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task FailedRecoveryReadDoesNotPublishPartialResourceSnapshot()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedRecovery>(Parameters());
            var original = state.Component!.GetResource();
            state.FailStatuses = true;
            await state.Component.SetParametersAsync(Parameters());
            Assert.Same(original, state.Component.GetResource());
        });
    }

    [Fact]
    public async Task DisposalIgnoresPendingResponse()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedRecovery>(Parameters());
            state.Component!.Dispose();
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Null(state.Component.GetResource());
        });
    }

    [Fact]
    public async Task PausedAutoRefreshKeepsSnapshotButAllowsManualRefreshAndResourceChanges()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedRecovery>(Parameters());
            state.Component!.Pause();
            await state.Component.SetParametersAsync(Parameters());
            Assert.Equal(1, state.Reads);
            Assert.Contains("read-test", rendered.ToHtmlString());
            await state.Component.Refresh();
            Assert.Equal(2, state.Reads);
            await state.Component.SetParametersAsync(Parameters("other"));
            Assert.Equal("other", ((Resource)state.Component.GetResource()!).Id);
            Assert.Equal(3, state.Reads);
        });
    }

    [Theory]
    [InlineData(ResourceRecoveryState.Scheduled, "Next attempt")]
    [InlineData(ResourceRecoveryState.Exhausted, "Restart limit reached")]
    [InlineData(ResourceRecoveryState.Disabled, "Disabled")]
    public async Task CurrentStateIsVisibleBeforePolicyDetails(ResourceRecoveryState status, string label)
    {
        var state = new Capture { Status = status };
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedRecovery>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains(label, html);
            Assert.Contains("Automatic restart policy", html);
            Assert.True(html.IndexOf(label, StringComparison.Ordinal) < html.IndexOf("Automatic restart policy", StringComparison.Ordinal));
            Assert.Equal(status == ResourceRecoveryState.Scheduled, html.Contains("Next attempt"));
            Assert.Equal(status != ResourceRecoveryState.Disabled, html.Contains("Attempts"));
            Assert.DoesNotContain("Not recorded", html);
        });
    }

    private static ParameterView Parameters(string id = "store") => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = id });
    private static async Task Render(Capture state, Func<HtmlRenderer, Task> test)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.AddSingleton<IResourceOrchestrationSettings>(DispatchProxy.Create<IResourceOrchestrationSettings, SettingsProxy>());
        var recovery = DispatchProxy.Create<IResourceRecoveryManager, RecoveryProxy>();
        ((RecoveryProxy)(object)recovery).State = state;
        services.AddSingleton(recovery);
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(state);
        var manager = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        ((ManagerProxy)(object)manager).State = state;
        services.AddSingleton(manager);
        services.AddSingleton(DispatchProxy.Create<ICoreShellRouteService, UnusedRoutes>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }
    public sealed class CapturedRecovery : GeneratedResourceRecovery
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public void Pause() => typeof(GeneratedResourceRecovery).GetProperty("AutoRefresh", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(this, false);
        public Task Refresh() => (Task)typeof(GeneratedResourceRecovery).GetMethod("LoadRecoveryAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(this, null)!;
        public object? GetResource() => typeof(GeneratedResourceRecovery).GetProperty("Resource", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(this);
    }
    public sealed class Capture
    {
        public CapturedRecovery? Component;
        public Func<Task> Read = () => Task.CompletedTask;
        public int Reads;
        public bool FailStatuses;
        public ResourceRecoveryState Status = ResourceRecoveryState.Healthy;
        public async Task<Resource?> Get(string id)
        {
            Reads++;
            await Read();
            return new Resource(id, id, "Configuration Store", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, [], RecoveryPolicies: [new(Enabled: true)]);
        }
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture State = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => State.Get((string)args![0]!),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    public class UnusedRoutes : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            Task.FromResult(new CoreShellResolvedTarget((CoreShellTarget)args![0]!, "#"));
    }
    public class SettingsProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => new ResourceHealthCheckIntervalSettings(10, false);
    }
    public class RecoveryProxy : DispatchProxy
    {
        public Capture State = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => State.FailStatuses
            ? Task.FromException<ResourceRecoveryStatus?>(new Exception("private details"))
            : Task.FromResult<ResourceRecoveryStatus?>(new((string)args![0]!, new(Enabled: State.Status != ResourceRecoveryState.Disabled),
                State.Status, NextAttemptAt: State.Status == ResourceRecoveryState.Scheduled ? DateTimeOffset.UtcNow : null,
                LastDetail: "read-test"));
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
