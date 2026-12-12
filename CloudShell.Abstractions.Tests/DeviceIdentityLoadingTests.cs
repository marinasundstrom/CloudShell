using System.Reflection;
using System.Text.RegularExpressions;
using CloudShell.ControlPlane.Providers;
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

public sealed class DeviceIdentityLoadingTests
{
    [Fact]
    public async Task PropertiesAndClaimsHaveSeparateSearchAndPageControls()
    {
        var device = Device() with
        {
            Properties = Enumerable.Range(1, 7).ToDictionary(i => $"property-{i}", i => $"value-{i}"),
            Claims = Enumerable.Range(1, 8).ToDictionary(i => $"claim-{i}", i => $"region-{i}")
        };
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDetails>(Parameters(device));
            var html = rendered.ToHtmlString();
            Assert.Contains("Search properties", html);
            Assert.Contains("Next properties", html);
            Assert.Contains("Search claims", html);
            Assert.Contains("Next claims", html);
            Assert.Contains("property-6", html);
            Assert.Contains("claim-6", html);
            Assert.DoesNotContain("property-7", html);
            Assert.DoesNotContain("claim-7", html);
            Assert.Contains("Reported state", html);
        }, () => Task.FromResult<Resource?>(Identity()));
    }

    [Fact]
    public async Task PendingIdentityLeavesDeviceAndEditorVisible()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async (renderer, _) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDetails>(Parameters());
            Assert.Contains("Factory sensor", rendered.ToHtmlString());
            Assert.Contains("Desired state", rendered.ToHtmlString());
            Assert.Contains("Resolving identity", rendered.ToHtmlString());
            pending.SetResult(Identity());
            await rendered.QuiescenceTask;
            Assert.Contains("Factory identity", rendered.ToHtmlString());
            Assert.Contains("href=\"/resources/identity\"", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task FailedRefreshRetainsIdentityAndEditorThenRetryRecovers()
    {
        var fail = false;
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDetails>(Parameters());
            var editorId = Regex.Match(rendered.ToHtmlString(), "code-editor-[a-f0-9]+-label").Value;
            Assert.NotEmpty(editorId);
            fail = true;
            await capture.Component!.Refresh();
            Assert.Contains("Factory identity", rendered.ToHtmlString());
            Assert.Contains("Retry identity", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
            Assert.Contains(editorId, rendered.ToHtmlString());
            fail = false;
            await capture.Component.Refresh();
            Assert.DoesNotContain("Unable to load identity details", rendered.ToHtmlString());
            Assert.Contains(editorId, rendered.ToHtmlString());
        }, () => fail ? Task.FromException<Resource?>(new Exception("private diagnostics")) : Task.FromResult<Resource?>(Identity()));
    }

    [Fact]
    public async Task LateResponseCannotReplaceAnotherIdentity()
    {
        var pending = new TaskCompletionSource<Resource?>();
        var reads = 0;
        await Render(async (renderer, capture) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDetails>(Parameters());
            capture.Component!.Device = Device() with { IdentityResourceId = "other" };
            await capture.Component.Refresh();
            pending.SetResult(Identity());
            await rendered.QuiescenceTask;
            Assert.Null(Property(capture.Component, "IdentityResource"));
            Assert.DoesNotContain("Factory identity", rendered.ToHtmlString());
        }, () => ++reads == 1 ? pending.Task : Task.FromResult<Resource?>(null));
    }

    [Fact]
    public async Task RepeatedParametersDoNotRestartPendingIdentityLookup()
    {
        var pending = new TaskCompletionSource<Resource?>();
        var reads = 0;
        await Render(async (renderer, capture) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDetails>(Parameters());
            await capture.Component!.Refresh();
            Assert.Equal(1, reads);
            pending.SetResult(Identity());
            await rendered.QuiescenceTask;
        }, () => { reads++; return pending.Task; });
    }

    [Fact]
    public async Task ChangedDesiredStateRegistersSafeNavigationSummaryAndRevertClearsIt()
    {
        await Render(async (renderer, capture) =>
        {
            await renderer.RenderComponentAsync<CapturedDetails>(Parameters());
            capture.Component!.Edit("{\"privateValue\":\"do-not-display\"}");
            var changes = capture.Component.Changes;
            Assert.True(changes.HasChanges);
            var field = Assert.Single(Assert.Single(changes.PendingEditors).Changes);
            Assert.Equal("Desired state", field.Field);
            Assert.Null(field.SavedValue);
            Assert.Null(field.ProposedValue);
            capture.Component.Edit("{}");
            Assert.False(changes.HasChanges);
        }, () => Task.FromResult<Resource?>(Identity()));
    }

    private static Resource Identity() => Registry() with { Id = "identity", Name = "Factory identity" };
    private static Resource Registry() => new("app", "Registry", "Device Registry", "test", "local", ResourceState.Running,
        [], "1", DateTimeOffset.UtcNow, [], TypeId: "devices.registry");
    private static DeviceRegistryRuntimeDevice Device() => new("sensor", "app", "Factory sensor", "device", "test", "identity", "sensor", "client", new Dictionary<string, string>(), new Dictionary<string, string>(), DateTimeOffset.UtcNow);
    private static object? Property(object component, string name) => typeof(DeviceRegistryDeviceDetails).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static object? Field(object component, string name) => typeof(DeviceRegistryDeviceDetails).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static ParameterView Parameters(DeviceRegistryRuntimeDevice? device = null) => ParameterView.FromDictionary(new Dictionary<string, object?> { ["Resource"] = Registry(), ["Device"] = device ?? Device(), ["DeviceManager"] = Create<IDeviceRegistryRuntimeDeviceManager>(new()) });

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
        public CapturedDetails? Component;
        public Func<Task<Resource?>> Lookup = null!;

    }
    public sealed class CapturedDetails : DeviceRegistryDeviceDetails
    {
        [Inject] public Capture Capture { get; set; } = null!;
        [Inject] public CloudShell.Components.UnsavedChangesState Changes { get; set; } = null!;
        public void Edit(string value) => typeof(DeviceRegistryDeviceDetails).GetMethod("DesiredStateChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, [value]);
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public async Task Refresh()
        {
            var task = (Task)typeof(DeviceRegistryDeviceDetails).GetMethod("LoadIdentityAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null)!;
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
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
