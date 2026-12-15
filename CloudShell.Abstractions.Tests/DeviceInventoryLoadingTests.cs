using System.Reflection;
using System.Text.RegularExpressions;
using CloudShell.ControlPlane.Providers;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers.UI.DeviceRegistry.Pages;
using CloudShell.Hosting.ResourceManager;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class DeviceInventoryLoadingTests
{
    [Theory]
    [InlineData(" STALE ", "stale")]
    [InlineData("disabled", "disabled")]
    [InlineData("revoked", "revoked")]
    [InlineData("online", "online")]
    [InlineData(null, "unknown")]
    public async Task DashboardLinksOnlyToPopulatedPresenceGroupsAndOmitsIdentityDetails(string? presence, string category)
    {
        var state = new Capture
        {
            Devices = () => ValueTask.FromResult<IReadOnlyList<DeviceRegistryRuntimeDevice>>(
                [Device() with { Presence = presence }])
        };
        await Render(async (renderer, _) =>
        {
            var context = new OperationsWorkspaceContext([], Registry(), "app", false, null, DateTimeOffset.UtcNow, r => r.Name);
            RenderFragment widget = builder =>
            {
                builder.OpenComponent<DeviceRegistryOverviewWidget>(0);
                builder.CloseComponent();
            };
            var rendered = await renderer.RenderComponentAsync<CascadingValue<OperationsWorkspaceContext>>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["Value"] = context, ["ChildContent"] = widget }));
            var html = rendered.ToHtmlString();
            Assert.Contains("Enrolled", html);
            Assert.Contains("View all devices", html);
            Assert.Single(Regex.Matches(html, @"enrolled-devices\?presence="));
            Assert.Contains($"enrolled-devices?presence={category}", html);
            Assert.DoesNotContain("Factory sensor", html);
        }, () => Task.FromResult<Resource?>(Registry()), state);
    }

    [Fact]
    public async Task PresenceAndProfileFiltersReachLaterPagesAndSurviveRefresh()
    {
        var state = new Capture
        {
            Devices = () => ValueTask.FromResult<IReadOnlyList<DeviceRegistryRuntimeDevice>>(
                [.. Enumerable.Range(1, 7).Select(i => Device() with
                {
                    Id = $"unit-{i}", Subject = $"Device {i}", Presence = i == 6 ? "stale" : "online",
                    EnrollmentProfileName = i >= 5 ? "North" : "South"
                })])
        };
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDevices>(Parameters());
            Assert.Contains("Next devices", rendered.ToHtmlString());
            Assert.DoesNotContain("unit-6", rendered.ToHtmlString());
            void Set(string name, string value) =>
                typeof(DeviceRegistryDevices).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(capture.Component, value);
            Set("Search", " NORTH ");
            Set("Presence", "Stale");
            await capture.Component!.Refresh();
            Assert.Contains("unit-6", rendered.ToHtmlString());
            Assert.Contains("1 of 7 devices", rendered.ToHtmlString());
            Set("Search", "south");
            await capture.Component.Refresh();
            Assert.Contains("No matching devices", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(Registry()), state);
    }

    [Fact]
    public async Task InitialLookupShowsLoadingInsteadOfUnavailable()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async (renderer, _) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDevices>(Parameters());
            Assert.Contains("Loading devices", rendered.ToHtmlString());
            Assert.DoesNotContain("Device Registry is unavailable", rendered.ToHtmlString());
            pending.SetResult(Registry());
            await rendered.QuiescenceTask;
            var html = rendered.ToHtmlString();
            Assert.Single(Regex.Matches(html, "Factory sensor"));
            Assert.Contains("data-stack=\"narrow\"", html);
            foreach (var label in new[] { "Device", "Enrollment profile", "Platform", "Presence", "Status", "Last seen" })
            {
                Assert.Matches($"<th scope=\"col\"[^>]*>{label}</th>", html);
                Assert.Contains($"aria-hidden=\"true\">{label}</div>", html);
            }
        }, () => pending.Task);
    }

    [Fact]
    public async Task PendingAndFailedRefreshKeepSelectedEditorMountedThenRetryRecovers()
    {
        var state = new Capture();
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDevices>(Parameters());
            capture.Component!.Select();
            var editorId = Regex.Match(rendered.ToHtmlString(), "code-editor-[a-f0-9]+-label").Value;
            Assert.NotEmpty(editorId);
            var pending = new TaskCompletionSource<IReadOnlyList<DeviceRegistryRuntimeDevice>>();
            state.Devices = () => new(pending.Task);
            var refresh = capture.Component.Refresh();
            await capture.Component.Refresh();
            Assert.Equal(2, state.DeviceReads);
            Assert.Contains(editorId, rendered.ToHtmlString());
            Assert.Contains("aria-busy=\"true\"", rendered.ToHtmlString());
            pending.SetException(new Exception("private diagnostics"));
            await refresh;
            Assert.Contains(editorId, rendered.ToHtmlString());
            Assert.Contains("Showing the last available device information", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
            state.Devices = () => ValueTask.FromResult<IReadOnlyList<DeviceRegistryRuntimeDevice>>([Device()]);
            await capture.Component.Refresh();
            Assert.Contains(editorId, rendered.ToHtmlString());
            Assert.DoesNotContain("Unable to load devices", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(Registry()), state);
    }

    [Fact]
    public async Task LateResponseCannotReplaceNewResourceSelection()
    {
        var pending = new TaskCompletionSource<Resource?>();
        var reads = 0;
        await Render(async (renderer, capture) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDevices>(Parameters());
            capture.Component!.ResourceId = "other";
            await capture.Component.Refresh();
            pending.SetResult(Registry());
            await rendered.QuiescenceTask;
            Assert.Null(Property(capture.Component, "Resource"));
            Assert.DoesNotContain("Factory sensor", rendered.ToHtmlString());
        }, () => ++reads == 1 ? pending.Task : Task.FromResult<Resource?>(null));
    }

    [Fact]
    public async Task RemovedSelectedDeviceReturnsToListAfterSuccessfulRefresh()
    {
        var state = new Capture();
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDevices>(Parameters());
            capture.Component!.Select();
            Assert.Contains("Desired state", rendered.ToHtmlString());
            state.Devices = () => ValueTask.FromResult<IReadOnlyList<DeviceRegistryRuntimeDevice>>([]);
            await capture.Component.Refresh();
            Assert.Null(Property(capture.Component, "SelectedDeviceId"));
            Assert.Contains("No enrolled devices", rendered.ToHtmlString());
            Assert.DoesNotContain("Desired state", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(Registry()), state);
    }

    private static Resource Registry() => new("app", "Registry", "Device Registry", "test", "local", ResourceState.Running,
        [], "1", DateTimeOffset.UtcNow, [], TypeId: "devices.registry");
    private static DeviceRegistryRuntimeDevice Device() => new("sensor", "app", "Factory sensor", "device", "test", "", "sensor", "client", new Dictionary<string, string>(), new Dictionary<string, string>(), DateTimeOffset.UtcNow);
    private static object? Property(object component, string name) => typeof(DeviceRegistryDevices).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static object? Field(object component, string name) => typeof(DeviceRegistryDevices).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static ParameterView Parameters() => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "app" });

    private static async Task Render(Func<HtmlRenderer, Capture, Task> test, Func<Task<Resource?>> lookup, Capture? capture = null)
    {
        capture ??= new();
        capture.Lookup = lookup;
        var services = new ServiceCollection();
        services.AddSingleton<CloudShell.Components.UnsavedChangesState>();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(capture);
        services.AddSingleton(Create<IResourceManager>(capture));
        services.AddSingleton(Create<IDeviceRegistryRuntimeDeviceManager>(capture));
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
        public CapturedDevices? Component;
        public Func<Task<Resource?>> Lookup = null!;
        public int DeviceReads;
        public Func<ValueTask<IReadOnlyList<DeviceRegistryRuntimeDevice>>> Devices = () => ValueTask.FromResult<IReadOnlyList<DeviceRegistryRuntimeDevice>>([Device()]);
    }
    public sealed class CapturedDevices : DeviceRegistryDevices
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public void Select()
        {
            typeof(DeviceRegistryDevices).GetMethod("SelectDevice", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, [Device()]);
            StateHasChanged();
        }
        public async Task Refresh()
        {
            var task = (Task)typeof(DeviceRegistryDevices).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null)!;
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
            "ListDevicesAsync" => ReadDevices(),
            _ => throw new NotSupportedException(method?.Name)
        };
        private ValueTask<IReadOnlyList<DeviceRegistryRuntimeDevice>> ReadDevices()
        {
            Capture.DeviceReads++;
            return Capture.Devices();
        }
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
