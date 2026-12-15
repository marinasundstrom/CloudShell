using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Components;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI.Configuration.Pages;
using CloudShell.Hosting.ResourceManager;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ConfigurationValuesLoadingTests
{
    [Fact]
    public async Task PendingValuesDoNotExposeAnEmptyEditableForm()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<ConfigurationStoreRuntimeSetting>>();
        var state = new Capture { Read = _ => new(pending.Task) };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedValues>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Loading configuration values", html);
            Assert.DoesNotContain("Save changes", html);
            Assert.DoesNotContain("unavailable", html);
            pending.SetResult([new("region", "west")]);
            await rendered.QuiescenceTask;
            Assert.Contains("west", rendered.ToHtmlString());
            Assert.Contains("Save changes", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task FailedValuesLoadOffersRetryAndRecoversWithoutPrivateDiagnostics()
    {
        var state = new Capture { Read = _ => ValueTask.FromException<IReadOnlyList<ConfigurationStoreRuntimeSetting>>(new Exception("private details")) };
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedValues>(Parameters());
            Assert.Contains("Configuration values could not be loaded", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
            Assert.DoesNotContain("Save changes", rendered.ToHtmlString());
            state.Read = _ => ValueTask.FromResult<IReadOnlyList<ConfigurationStoreRuntimeSetting>>([new("region", "east")]);
            await state.Component!.Retry();
            Assert.Contains("east", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task OldResourceResponseCannotReplaceNewResourceValues()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<ConfigurationStoreRuntimeSetting>>();
        var state = new Capture { Read = id => id == "store" ? new(pending.Task)
            : ValueTask.FromResult<IReadOnlyList<ConfigurationStoreRuntimeSetting>>([new("region", "new-resource")]) };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedValues>(Parameters());
            await state.Component!.SetParametersAsync(Parameters("other"));
            pending.SetResult([new("region", "old-resource")]);
            await rendered.QuiescenceTask;
            Assert.Contains("new-resource", rendered.ToHtmlString());
            Assert.DoesNotContain("old-resource", rendered.ToHtmlString());
        });
    }

    private static ParameterView Parameters(string id = "store") => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = id });
    private static async Task Render(Capture capture, Func<HtmlRenderer, Task> test)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.Configure<ResourceManagerUiOptions>(_ => { });
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(new UnsavedChangesState());
        services.AddSingleton(capture);
        services.AddSingleton<IConfigurationStoreRuntimeSettingManager>(capture);
        services.AddSingleton<ICloudShellAuthorizationService, AllowAccess>();
        services.AddSingleton(DispatchProxy.Create<IResourceManager, ManagerProxy>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }
    public sealed class CapturedValues : ConfigurationStoreValues
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public async Task Retry()
        {
            await (Task)typeof(ConfigurationStoreValues).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null)!;
            StateHasChanged();
        }
    }
    public sealed class Capture : IConfigurationStoreRuntimeSettingManager
    {
        public CapturedValues? Component;
        public Func<string, ValueTask<IReadOnlyList<ConfigurationStoreRuntimeSetting>>> Read = _ => ValueTask.FromResult<IReadOnlyList<ConfigurationStoreRuntimeSetting>>([]);
        public ValueTask<IReadOnlyList<ConfigurationStoreRuntimeSetting>> ListSettingsAsync(string resourceId, CancellationToken cancellationToken = default) => Read(resourceId);
        public ValueTask UpdateSettingsAsync(ProviderRuntimeResourceContext resource, IReadOnlyList<ConfigurationStoreRuntimeSetting> settings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
    public class ManagerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => Task.FromResult<Resource?>(new((string)args![0]!, "Store", "Configuration Store", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, [])),
            "GetResourceGroupForResourceAsync" => Task.FromResult<ResourceGroup?>(null),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    private sealed class AllowAccess : ICloudShellAuthorizationService
    {
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) => true;
        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => true;
        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) => true;
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
