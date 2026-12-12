using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Logs;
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

public sealed class ResourceActivityLoadingTests
{
    [Fact]
    public async Task FiltersStartCollapsedAndActivityRemainsVisible()
    {
        await Render(new Capture(), async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedActivity>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("aria-controls=\"activity-filters\"", html);
            Assert.Contains("aria-expanded=\"false\"", html);
            Assert.Contains("class=\"resource-activity-filters\" hidden", html);
            Assert.Contains("Recorded activity", html);
            Assert.Contains("Triggered by system", html);
            Assert.Contains("resource-severity-icon", html);
        });
    }

    [Fact]
    public async Task InitialFailureStaysLocalAndCanBeRetried()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedActivity>(Parameters());
            Assert.Contains("Loading resource activity", rendered.ToHtmlString());
            Assert.DoesNotContain("No activity", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await rendered.QuiescenceTask;
            Assert.Contains("Resource activity could not be loaded", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters());
            Assert.Contains("Activity groups", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task RefreshFailureKeepsSnapshotAndCoalescesPendingReads()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedActivity>(Parameters());
            Assert.Contains("Recorded activity", rendered.ToHtmlString());
            var pending = new TaskCompletionSource();
            state.Read = () => pending.Task;
            var refresh = state.Component!.SetParametersAsync(Parameters());
            await state.Component.SetParametersAsync(Parameters());
            Assert.Equal(2, state.Reads);
            Assert.Contains("Refreshing Activity", rendered.ToHtmlString());
            Assert.Contains("Recorded activity", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await refresh;
            Assert.Contains("Recorded activity", rendered.ToHtmlString());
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
            var rendered = renderer.BeginRenderingComponent<CapturedActivity>(Parameters());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters("other"));
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Equal("other", ((IReadOnlyList<ResourceEvent>)state.Component.GetSnapshot()!)[0].ResourceId);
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
            var rendered = renderer.BeginRenderingComponent<CapturedActivity>(Parameters());
            state.Component!.Dispose();
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Empty((IReadOnlyList<ResourceEvent>)state.Component.GetSnapshot()!);
        });
    }

    [Fact]
    public async Task DraftFiltersAreNotUsedByPollingUntilApplied()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedActivity>(Parameters());
            state.Component!.SetDraft("custom.event");
            await state.Component.SetParametersAsync(Parameters());
            Assert.Null(state.LastQuery!.EventType);
            await state.Component.Apply();
            Assert.Equal("custom.event", state.LastQuery!.EventType);
        });
    }

    [Fact]
    public async Task CorrelationChangeIgnoresOldResponse()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedActivity>(Parameters());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "store", ["TraceId"] = "new-trace" }));
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Equal("new-trace", ((IReadOnlyList<ResourceEvent>)state.Component.GetSnapshot()!)[0].TraceId);
        });
    }

    private static ParameterView Parameters(string id = "store") => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = id });
    private static async Task Render(Capture state, Func<HtmlRenderer, Task> test)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(state);
        services.AddSingleton<NavigationManager, TestNavigation>();
        services.AddSingleton(DispatchProxy.Create<ICoreShellRouteService, UnusedRoutes>());
        var manager = DispatchProxy.Create<IResourceEventManager, ManagerProxy>();
        ((ManagerProxy)(object)manager).State = state;
        services.AddSingleton(manager);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }
    public sealed class CapturedActivity : ResourceActivity
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public void SetDraft(string value) => typeof(ResourceActivity).GetProperty("EventTypeFilter", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(this, value);
        public Task Apply() => (Task)typeof(ResourceActivity).GetMethod("ApplyFilters", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(this, null)!;
        public Task Refresh() => (Task)typeof(ResourceActivity).GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(this, null)!;
        public object? GetSnapshot() => typeof(ResourceActivity).GetProperty("Events", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(this);
    }
    public sealed class Capture
    {
        public CapturedActivity? Component;
        public Func<Task> Read = () => Task.CompletedTask;
        public int Reads;
        public ResourceEventQuery? LastQuery;
        public async Task<IReadOnlyList<ResourceEvent>> Get(ResourceEventQuery query)
        {
            Reads++;
            LastQuery = query;
            await Read();
            return [new(query.ResourceId!, "custom.event", "Recorded activity", DateTimeOffset.UtcNow, TraceId: query.TraceId)];
        }
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture State = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "ListResourceEventsAsync" => State.Get((ResourceEventQuery)args![0]!),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    public class UnusedRoutes : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => Task.FromResult(new CoreShellResolvedTarget((CoreShellTarget)args![0]!, "#"));
    }
    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation() => Initialize("http://localhost/", "http://localhost/resources");
        protected override void NavigateToCore(string uri, bool forceLoad) { }
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
