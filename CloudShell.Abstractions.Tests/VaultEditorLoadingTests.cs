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

public sealed class VaultEditorLoadingTests
{
    [Theory]
    [InlineData(typeof(CapturedSecrets), "secrets")]
    [InlineData(typeof(CapturedCertificates), "certificates")]
    public async Task PendingLoadDoesNotExposeEditorAndFailureCanBeRetried(Type panel, string noun)
    {
        var pending = new TaskCompletionSource();
        var capture = new Capture { Read = () => pending.Task };
        await Render(capture, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent(panel, Parameters());
            Assert.Contains($"Loading {noun}", rendered.ToHtmlString());
            Assert.DoesNotContain("Save changes", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await rendered.QuiescenceTask;
            Assert.Contains("could not be loaded", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
            Assert.DoesNotContain("Save changes", rendered.ToHtmlString());
            capture.Read = () => Task.CompletedTask;
            await capture.Call("LoadAsync");
            Assert.Equal(true, capture.Get("CanEdit"));
        });
    }

    [Theory]
    [InlineData(typeof(CapturedSecrets))]
    [InlineData(typeof(CapturedCertificates))]
    public async Task SaveSuccessWithReloadFailureCanRetryWithoutResaving(Type panel)
    {
        var capture = new Capture();
        await Render(capture, async renderer =>
        {
            await renderer.RenderComponentAsync(panel, Parameters());
            capture.FailAfterSave = true;
            await capture.Call("SaveAsync");
            Assert.Equal(true, capture.Get("Saved"));
            Assert.Equal(true, capture.Get("ReloadRequired"));
            Assert.Equal(false, capture.Get("CanEdit"));
            Assert.False((bool)capture.Field("Dirty")!);
            Assert.Contains("could not be loaded", (string)capture.Field("LoadError")!);
            capture.Read = () => Task.CompletedTask;
            await capture.Call("LoadAsync");
            Assert.Equal(true, capture.Get("Saved"));
            Assert.Equal(false, capture.Get("ReloadRequired"));
            Assert.Equal(true, capture.Get("CanEdit"));
            Assert.Equal(1, capture.Saves);
        });
    }

    [Theory]
    [InlineData(typeof(CapturedSecrets))]
    [InlineData(typeof(CapturedCertificates))]
    public async Task FailedSaveRetainsUnsavedDraft(Type panel)
    {
        var capture = new Capture { FailSave = true };
        await Render(capture, async renderer =>
        {
            await renderer.RenderComponentAsync(panel, Parameters());
            var entries = (System.Collections.IList)capture.Get(panel == typeof(CapturedSecrets) ? "Secrets" : "Certificates")!;
            var entry = entries[0]!;
            entry.GetType().GetProperty("Name")!.SetValue(entry, "test-artifact");
            entry.GetType().GetProperty("Value")!.SetValue(entry, "test-draft-content");
            capture.Component!.GetType().BaseType!.GetMethod("ClearSaved", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(capture.Component, null);
            await capture.Call("SaveAsync");
            Assert.Equal(false, capture.Get("Saved"));
            Assert.True((bool)capture.Field("Dirty")!);
            Assert.Contains("changes are still available", (string)capture.Get("ErrorMessage")!);
            Assert.Equal(true, capture.Get("CanEdit"));
            Assert.Equal("test-draft-content", entry.GetType().GetProperty("Value")!.GetValue(entry));
        });
    }

    [Theory]
    [InlineData(typeof(CapturedSecrets), "Secrets", "Value")]
    [InlineData(typeof(CapturedSecrets), "Secrets", "Version")]
    [InlineData(typeof(CapturedCertificates), "Certificates", "Value")]
    [InlineData(typeof(CapturedCertificates), "Certificates", "Version")]
    [InlineData(typeof(CapturedCertificates), "Certificates", "Subject")]
    [InlineData(typeof(CapturedCertificates), "Certificates", "ContentType")]
    [InlineData(typeof(CapturedCertificates), "Certificates", "Thumbprint")]
    [InlineData(typeof(CapturedCertificates), "Certificates", "NotBefore")]
    [InlineData(typeof(CapturedCertificates), "Certificates", "Expires")]
    public async Task UnnamedPopulatedRowCannotBeSilentlyDiscarded(Type panel, string rows, string field)
    {
        var capture = new Capture();
        await Render(capture, async renderer =>
        {
            await renderer.RenderComponentAsync(panel, Parameters());
            var entries = (System.Collections.IList)capture.Get(rows)!;
            var entry = entries[0]!;
            var property = entry.GetType().GetProperty(field)!;
            property.SetValue(entry, "test-draft");
            capture.Component!.GetType().BaseType!.GetMethod("ClearSaved", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(capture.Component, null);
            await capture.Call("SaveAsync");
            Assert.Equal(0, capture.Saves);
            Assert.Contains("Enter a name", (string)capture.Get("ErrorMessage")!);
            Assert.True((bool)capture.Field("Dirty")!);
            Assert.Same(entry, entries[0]);
            Assert.Equal("test-draft", property.GetValue(entry));
            Assert.DoesNotContain("test-draft", (string)capture.Get("ErrorMessage")!);
        });
    }

    [Theory]
    [InlineData(typeof(CapturedSecrets), "Secrets", "IsExisting")]
    [InlineData(typeof(CapturedCertificates), "Certificates", "IsExisting")]
    [InlineData(typeof(CapturedCertificates), "Certificates", "HasPrivateKey")]
    public async Task UnnamedExistingOrPrivateKeyEntryRequiresName(Type panel, string rows, string field)
    {
        var capture = new Capture();
        await Render(capture, async renderer =>
        {
            await renderer.RenderComponentAsync(panel, Parameters());
            var entry = ((System.Collections.IList)capture.Get(rows)!)[0]!;
            entry.GetType().GetProperty(field)!.SetValue(entry, true);
            await capture.Call("SaveAsync");
            Assert.Equal(0, capture.Saves);
            Assert.Contains("Enter a name", (string)capture.Get("ErrorMessage")!);
        });
    }

    private static ParameterView Parameters() => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "vault" });
    private static async Task Render(Capture capture, Func<HtmlRenderer, Task> test)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.Configure<ResourceManagerUiOptions>(_ => { });
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(new UnsavedChangesState());
        services.AddSingleton(capture);
        services.AddSingleton<ISecretsVaultRuntimeSecretManager>(capture);
        services.AddSingleton<ICloudShellAuthorizationService, AllowAccess>();
        services.AddSingleton(DispatchProxy.Create<IResourceManager, ManagerProxy>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }
    public sealed class CapturedSecrets : SecretsVaultSecrets
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
    }
    public sealed class CapturedCertificates : SecretsVaultCertificates
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
    }
    public sealed class Capture : ISecretsVaultRuntimeSecretManager
    {
        public ComponentBase? Component;
        public Func<Task> Read = () => Task.CompletedTask;
        public bool FailAfterSave, FailSave;
        public int Saves;
        private Type Type => Component!.GetType().BaseType!;
        public object? Get(string name) => Type.GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Component);
        public object? Field(string name) => Type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Component);
        public Task Call(string name) => (Task)Type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Component, null)!;
        public async ValueTask<IReadOnlyList<SecretsVaultRuntimeSecret>> ListSecretsAsync(string resourceId, CancellationToken cancellationToken = default) { await Read(); return []; }
        public async ValueTask<IReadOnlyList<SecretsVaultRuntimeCertificate>> ListCertificatesAsync(string resourceId, CancellationToken cancellationToken = default) { await Read(); return []; }
        private ValueTask Save()
        {
            Saves++;
            if (FailSave) return ValueTask.FromException(new Exception("private details"));
            if (FailAfterSave) Read = () => Task.FromException(new Exception("private details"));
            return ValueTask.CompletedTask;
        }
        public ValueTask UpdateSecretsAsync(ProviderRuntimeResourceContext resource, IReadOnlyList<SecretsVaultRuntimeSecret> secrets, CancellationToken cancellationToken = default) => Save();
        public ValueTask UpdateCertificatesAsync(ProviderRuntimeResourceContext resource, IReadOnlyList<SecretsVaultRuntimeCertificate> certificates, CancellationToken cancellationToken = default) => Save();
    }
    public class ManagerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => Task.FromResult<Resource?>(new((string)args![0]!, "Vault", "Secrets Vault", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, [])),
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
