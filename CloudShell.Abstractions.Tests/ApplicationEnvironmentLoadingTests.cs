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

public sealed class ApplicationEnvironmentLoadingTests
{
    [Fact]
    public async Task PendingLookupShowsLoadingInsteadOfUnavailable()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async (renderer, _) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedEnvironment>(Parameters());
            Assert.Contains("Loading environment variables", rendered.ToHtmlString());
            Assert.DoesNotContain("Environment is unavailable", rendered.ToHtmlString());
            pending.SetResult(null);
            await rendered.QuiescenceTask;
            Assert.Contains("Environment is unavailable", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task FailedReferenceOffersRetryWithoutPrivateDiagnostics()
    {
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedEnvironment>(Parameters());
            Assert.Contains("Unable to load environment variables", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
            Assert.DoesNotContain("No environment variables", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(App()), new() { Fail = true });
    }

    [Fact]
    public async Task FailedRefreshRetainsSnapshotThenRetryRecovers()
    {
        var state = new Capture();
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedEnvironment>(Parameters());
            Assert.Contains("development", rendered.ToHtmlString());
            Assert.Contains("Team vault/service-key", rendered.ToHtmlString());
            Assert.Contains("/resources/vault", rendered.ToHtmlString());
            Assert.DoesNotContain("test-value-must-be-redacted", rendered.ToHtmlString());
            var component = capture.Component!;
            var original = Property(component, "Resource");
            Assert.NotNull(original);
            state.Fail = true;
            await component.Refresh();
            Assert.Same(original, Property(component, "Resource"));
            Assert.Contains("development", rendered.ToHtmlString());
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
            var rendered = renderer.BeginRenderingComponent<CapturedEnvironment>(Parameters());
            capture.Component!.ResourceId = "other";
            await capture.Component.Refresh();
            pending.SetResult(App());
            await rendered.QuiescenceTask;
            Assert.Null(Property(capture.Component, "Resource"));
        }, () => ++reads == 1 ? pending.Task : Task.FromResult<Resource?>(null));
    }

    [Fact]
    public async Task InvalidEntriesDoNotHideResolvedLinksOrRevealCredentials()
    {
        var app = App() with
        {
            Attributes = new Dictionary<string, string>
            {
                [CloudShell.ControlPlane.Providers.EnvironmentVariablesCapabilityProvider.AttributeId.ToString()] =
                    """
                    {
                      "API_KEY": "fixture-hidden",
                      "DB_CONNECTION_STRING": {"value":"fixture-hidden"},
                      "PRIVATE_KEY": "fixture-hidden",
                      "INCOMPLETE": {"secretRef":{"name":"missing"}},
                      "INVALID": {"configurationSettingRef":null},
                      "OTHER": {"value":{"nested":"fixture-hidden"}},
                      "SERVICE": {"secretRef":{"vaultResourceId":"vault","name":"service-key"}}
                    }
                    """
            }
        };
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedEnvironment>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Unresolved reference", html);
            Assert.Contains("Unsupported definition", html);
            Assert.Contains("/resources/vault", html);
            Assert.Contains("Redacted", html);
            Assert.DoesNotContain("fixture-hidden", html);
        }, () => Task.FromResult<Resource?>(app));
    }

    [Fact]
    public async Task FiltersOnlyNamesAndSourcesBeforePaging()
    {
        var app = App() with
        {
            Attributes = new Dictionary<string, string>
            {
                [CloudShell.ControlPlane.Providers.EnvironmentVariablesCapabilityProvider.AttributeId.ToString()] =
                    System.Text.Json.JsonSerializer.Serialize(Enumerable.Range(1, 12)
                        .ToDictionary(i => $"ZONE_{i:00}", i => $"area-{i}"))
            }
        };
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedEnvironment>(Parameters());
            Assert.Contains("Next variables", rendered.ToHtmlString());
            Assert.DoesNotContain("ZONE_12", rendered.ToHtmlString());
            await capture.Component!.Filter("area-12", "Literal");
            Assert.Contains("No matching variables", rendered.ToHtmlString());
            await capture.Component.Filter(" zone_12 ", "Literal");
            Assert.Contains("ZONE_12", rendered.ToHtmlString());
            Assert.DoesNotContain("Next variables", rendered.ToHtmlString());
            await capture.Component.Filter("zone_12", "Secret");
            Assert.Contains("No matching variables", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(app));
    }

    private static Resource App() => new("app", "App", "Container app", "test", "local", ResourceState.Running,
        [], "1", DateTimeOffset.UtcNow, [], TypeId: "application.container-app",
        Attributes: new Dictionary<string, string>
        {
            [CloudShell.ControlPlane.Providers.EnvironmentVariablesCapabilityProvider.AttributeId.ToString()] =
                """{"MODE":{"value":"development"},"API_TOKEN":{"value":"test-value-must-be-redacted"},"CREDENTIAL":{"secretRef":{"vaultResourceId":"vault","name":"service-key"}}}"""
        });
    private static object? Property(object component, string name) => typeof(ApplicationEnvironment).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static object? Field(object component, string name) => typeof(ApplicationEnvironment).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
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
        public CapturedEnvironment? Component;
        public Func<Task<Resource?>> Lookup = null!;
        public bool Fail;
    }
    public sealed class CapturedEnvironment : ApplicationEnvironment
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public Task Filter(string query, string source)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ApplicationEnvironment).GetProperty("Search", flags)!.SetValue(this, query);
            typeof(ApplicationEnvironment).GetProperty("SourceFilter", flags)!.SetValue(this, source);
            return InvokeAsync(StateHasChanged);
        }

        public Task Refresh() => (Task)typeof(ApplicationEnvironment).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null)!;
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture Capture = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => (string)args![0]! == "vault"
                ? Capture.Fail ? Task.FromException<Resource?>(new Exception("private diagnostics"))
                    : Task.FromResult<Resource?>(App() with { Id = "vault", Name = "Team vault" })
                : Capture.Lookup(),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
