using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers.UI.DeviceRegistry.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class DeviceEnrollmentLoadingTests
{
    [Fact]
    public async Task InitialLookupShowsLoadingInsteadOfEmptyPolicy()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async (renderer, _) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedEnrollment>(Parameters());
            Assert.Contains("Loading enrollment profiles", rendered.ToHtmlString());
            Assert.DoesNotContain("No enrollment profiles", rendered.ToHtmlString());
            pending.SetResult(Registry());
            await rendered.QuiescenceTask;
            Assert.Contains("factory-europe", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task PendingRefreshRetainsPolicyAndDoesNotRestartForSameParameters()
    {
        var pending = new TaskCompletionSource<Resource?>();
        var reads = 0;
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedEnrollment>(Parameters());
            var refresh = capture.Component!.Refresh();
            await capture.Component.Refresh();
            Assert.Equal(2, reads);
            Assert.Contains("factory-europe", rendered.ToHtmlString());
            Assert.DoesNotContain("Loading enrollment profiles", rendered.ToHtmlString());
            Assert.Contains("aria-busy=\"true\"", rendered.ToHtmlString());
            pending.SetResult(Registry());
            await refresh;
        }, () => ++reads == 1 ? Task.FromResult<Resource?>(Registry()) : pending.Task);
    }

    [Fact]
    public async Task FailedInventoryRefreshRetainsPolicyAndRetryRecovers()
    {
        var state = new Capture();
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedEnrollment>(Parameters());
            var component = capture.Component!;
            var original = Property(component, "Resource");
            state.Fail = true;
            await component.Refresh();
            Assert.Same(original, Property(component, "Resource"));
            Assert.Contains("factory-europe", rendered.ToHtmlString());
            Assert.Contains("Showing the last available enrollment information", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
            state.Fail = false;
            await component.Refresh();
            Assert.DoesNotContain("Unable to load", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(Registry()), state);
    }

    [Fact]
    public async Task LateResponseCannotReplaceNewResourceSelection()
    {
        var pending = new TaskCompletionSource<Resource?>();
        var reads = 0;
        await Render(async (renderer, capture) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedEnrollment>(Parameters());
            capture.Component!.ResourceId = "other";
            await capture.Component.Refresh();
            pending.SetResult(Registry());
            await rendered.QuiescenceTask;
            Assert.Null(Property(capture.Component, "Resource"));
            Assert.DoesNotContain("factory-europe", rendered.ToHtmlString());
        }, () => ++reads == 1 ? pending.Task : Task.FromResult<Resource?>(null));
    }

    [Fact]
    public async Task ProfileFiltersApplyBeforePagingAndSurviveRefresh()
    {
        var registry = Registry() with
        {
            Attributes = new Dictionary<string, string>
            {
                [CloudShell.ControlPlane.Providers.DeviceRegistryResourceTypeProvider.Attributes.EnrollmentProfiles.ToString()] =
                    System.Text.Json.JsonSerializer.Serialize(Enumerable.Range(1, 6).Select(i => new
                    {
                        Name = $"Factory {i}",
                        Kind = i == 6 ? "individual" : "group",
                        Policy = new { SubjectPrefixes = new[] { $"gateway-{i}" } },
                        PermissionGrants = new[] { new { TargetResourceId = "app", Permission = "events.publish" } }
                    }))
            }
        };
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedEnrollment>(Parameters());
            Assert.Contains("Next profiles", rendered.ToHtmlString());
            Assert.DoesNotContain("Factory 6", rendered.ToHtmlString());
            var component = capture.Component!;
            await component.Filter(" GaTEway-6 ", "Group");
            Assert.Contains("No matching profiles", rendered.ToHtmlString());
            await component.Filter("publish", "Individual");
            await component.Refresh();
            Assert.Contains("Factory 6", rendered.ToHtmlString());
            Assert.DoesNotContain("Next profiles", rendered.ToHtmlString());
            Assert.Contains("1 of 6 profiles", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(registry));
    }

    private static Resource Registry() => new("app", "Registry", "Device Registry", "test", "local", ResourceState.Running,
        [], "1", DateTimeOffset.UtcNow, [], TypeId: "devices.registry",
        Attributes: new Dictionary<string, string>
        {
            [CloudShell.ControlPlane.Providers.DeviceRegistryResourceTypeProvider.Attributes.AllowedSubjectPrefixes.ToString()] = "[\"factory-europe\"]"
        });
    private static object? Property(object component, string name) => typeof(DeviceRegistryEnrollmentProfiles).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static object? Field(object component, string name) => typeof(DeviceRegistryEnrollmentProfiles).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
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
        public CapturedEnrollment? Component;
        public Func<Task<Resource?>> Lookup = null!;
        public bool Fail;
    }
    public sealed class CapturedEnrollment : DeviceRegistryEnrollmentProfiles
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public Task Filter(string query, string kind)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(DeviceRegistryEnrollmentProfiles).GetProperty("Search", flags)!.SetValue(this, query);
            typeof(DeviceRegistryEnrollmentProfiles).GetProperty("KindFilter", flags)!.SetValue(this, kind);
            return InvokeAsync(StateHasChanged);
        }

        public async Task Refresh()
        {
            var task = (Task)typeof(DeviceRegistryEnrollmentProfiles).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null)!;
            StateHasChanged();
            await task;
            StateHasChanged();
        }
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture Capture = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => Capture.Lookup(),
            "ListResourcesAsync" => Capture.Fail
                ? Task.FromException<IReadOnlyList<Resource>>(new Exception("private diagnostics"))
                : Task.FromResult<IReadOnlyList<Resource>>([Registry()]),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
