using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers.UI.Shared.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ApplicationConfigurationLoadingTests
{
    [Fact]
    public async Task PendingLookupShowsLoadingInsteadOfUnavailable()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async (renderer, _) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedConfiguration>(Parameters());
            Assert.Contains("Loading resource properties", rendered.ToHtmlString());
            Assert.DoesNotContain("Configuration is unavailable", rendered.ToHtmlString());
            pending.SetResult(null);
            await rendered.QuiescenceTask;
            Assert.Contains("Configuration is unavailable", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task FailedDependencyInventoryOffersRetryWithoutPrivateDiagnostics()
    {
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedConfiguration>(Parameters());
            Assert.Contains("Unable to load resource properties", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
            Assert.DoesNotContain("No startup dependencies", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(App()), new() { Fail = true });
    }

    [Fact]
    public async Task FailedRefreshRetainsSnapshotThenRetryRecovers()
    {
        var state = new Capture();
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedConfiguration>(Parameters());
            Assert.Contains("Team vault", rendered.ToHtmlString());
            Assert.Contains("/resources/vault", rendered.ToHtmlString());
            var component = capture.Component!;
            var original = Property(component, "Resource");
            Assert.NotNull(original);
            state.Fail = true;
            await component.Refresh();
            Assert.Same(original, Property(component, "Resource"));
            Assert.Contains("Team vault", rendered.ToHtmlString());
            Assert.NotNull(Field(component, "LoadError"));
            state.Fail = false;
            await component.Refresh();
            Assert.Null(Field(component, "LoadError"));
        }, () => Task.FromResult<Resource?>(App()), state);
    }

    [Fact]
    public async Task LateResponseCannotReplaceNewResourceSelection()
    {
        var pending = new TaskCompletionSource<Resource?>();
        var reads = 0;
        await Render(async (renderer, capture) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedConfiguration>(Parameters());
            capture.Component!.ResourceId = "other";
            await capture.Component.Refresh();
            pending.SetResult(App());
            await rendered.QuiescenceTask;
            Assert.Null(Property(capture.Component, "Resource"));
        }, () => ++reads == 1 ? pending.Task : Task.FromResult<Resource?>(null));
    }

    private static Resource App() => new("app", "App", "Container app", "test", "local", ResourceState.Running,
        [], "1", DateTimeOffset.UtcNow, ["vault"], TypeId: "application.container-app");
    private static object? Property(object component, string name) => typeof(ApplicationConfiguration).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static object? Field(object component, string name) => typeof(ApplicationConfiguration).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static ParameterView Parameters() => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "app" });

    private static async Task Render(Func<HtmlRenderer, Capture, Task> test, Func<Task<Resource?>> lookup, Capture? capture = null)
    {
        capture ??= new();
        capture.Lookup = lookup;
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(capture);
        services.AddSingleton(Create<IResourceManager>(capture));
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer, capture));
    }
    private static T Create<T>(Capture capture) where T : class
    {
        var service = DispatchProxy.Create<T, ManagerProxy>();
        ((ManagerProxy)(object)service).Capture = capture;
        return service;
    }
    public sealed class Capture
    {
        public CapturedConfiguration? Component;
        public Func<Task<Resource?>> Lookup = null!;
        public bool Fail;
    }
    public sealed class CapturedConfiguration : ApplicationConfiguration
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public Task Refresh() => (Task)typeof(ApplicationConfiguration).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null)!;
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture Capture = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => Capture.Lookup(),
            "ListResourcesAsync" => Capture.Fail
                ? Task.FromException<IReadOnlyList<Resource>>(new Exception("private diagnostics"))
                : Task.FromResult<IReadOnlyList<Resource>>([App() with { Id = "vault", Name = "Team vault" }]),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
