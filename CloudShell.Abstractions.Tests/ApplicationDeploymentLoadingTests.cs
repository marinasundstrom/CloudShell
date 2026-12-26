using CloudShell.Abstractions.Logs;

using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Components;
using CloudShell.ControlPlane.Providers.UI.ContainerApplication.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ApplicationDeploymentLoadingTests
{
    [Fact]
    public async Task PendingLookupShowsLoadingInsteadOfUnavailable()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async (renderer, _) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDeployment>(Parameters());
            Assert.Contains("Loading deployment", rendered.ToHtmlString());
            Assert.DoesNotContain("deployment is unavailable", rendered.ToHtmlString());
            pending.SetResult(null);
            await rendered.QuiescenceTask;
            Assert.Contains("deployment is unavailable", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task DeploymentDisplaysDesiredAndServingImagesIndependently()
    {
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDeployment>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Desired revision", html);
            Assert.Contains("orders:next", html);
            Assert.Contains("Serving revision", html);
            Assert.Contains("orders:previous", html);
        }, () => Task.FromResult<Resource?>(App()), new()
        {
            Revision = new("app", "orders:next", "orders:previous", true)
        });
    }

    [Fact]
    public async Task FailedHistoryOffersRetryWithoutPrivateDiagnostics()
    {
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDeployment>(Parameters());
            Assert.Contains("Unable to load deployment information", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
            Assert.DoesNotContain("No image deployment has been recorded", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(App()), new() { Fail = true });
    }

    [Fact]
    public async Task FailedRefreshRetainsSnapshotAndDraftThenRetryRecovers()
    {
        var state = new Capture();
        await Render(async (renderer, capture) =>
        {
            await renderer.RenderComponentAsync<CapturedDeployment>(Parameters());
            var component = capture.Component!;
            var original = Property(component, "Resource");
            Assert.Equal(true, Property(component, "CanEditDeployment"));
            SetProperty(component, "DeploymentImage", "edited/image:next");
            state.Fail = true;
            await component.Refresh();
            Assert.Same(original, Property(component, "Resource"));
            Assert.Equal("edited/image:next", Property(component, "DeploymentImage"));
            Assert.NotNull(Field(component, "LoadError"));
            Assert.Equal(false, Property(component, "CanEditDeployment"));
            state.Fail = false;
            await component.Refresh();
            Assert.Null(Field(component, "LoadError"));
            Assert.Equal(true, Property(component, "CanEditDeployment"));
            Assert.Equal("edited/image:next", Property(component, "DeploymentImage"));
        }, () => Task.FromResult<Resource?>(App()), state);
    }

    [Fact]
    public async Task RefreshShowsBusyStateWithoutInsertingAnotherPanel()
    {
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDeployment>(Parameters());
            var before = rendered.ToHtmlString();
            var pending = new TaskCompletionSource<Resource?>();
            capture.Lookup = () => pending.Task;
            var refresh = capture.Component!.SetParametersAsync(Parameters());
            var during = rendered.ToHtmlString();
            Assert.Contains("aria-busy=\"true\"", during);
            Assert.Contains("Refreshing Current image", during);
            Assert.DoesNotContain("Loading deployment", during);
            Assert.Equal(before.Split("<section").Length, during.Split("<section").Length);
            Assert.Contains("Deploy image", during);
            pending.SetResult(App());
            await refresh;
            Assert.DoesNotContain("aria-busy=\"true\"", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(App()));
    }

    [Fact]
    public async Task LateResponseCannotReplaceNewResourceSelection()
    {
        var pending = new TaskCompletionSource<Resource?>();
        var reads = 0;
        await Render(async (renderer, capture) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDeployment>(Parameters());
            capture.Component!.ResourceId = "other";
            await capture.Component.Refresh();
            pending.SetResult(App());
            await rendered.QuiescenceTask;
            Assert.Null(Property(capture.Component, "Resource"));
        }, () => ++reads == 1 ? pending.Task : Task.FromResult<Resource?>(null));
    }

    [Fact]
    public async Task SuccessfulDeploymentWithFailedRefreshKeepsOutcomeAndRetryDoesNotRedeploy()
    {
        await Render(async (renderer, capture) =>
        {
            await renderer.RenderComponentAsync<CapturedDeployment>(Parameters());
            var component = capture.Component!;
            var original = Property(component, "Resource");
            SetProperty(component, "DeploymentImage", "edited/image:next");
            capture.Deploy = () =>
            {
                capture.Fail = true;
                return Task.FromResult(ResourceProcedureResult.Completed("Image update accepted."));
            };
            await component.Deploy();
            Assert.Equal("Image update accepted.", Property(component, "ImageDeploymentMessage"));
            Assert.Same(original, Property(component, "Resource"));
            Assert.NotNull(Field(component, "LoadError"));
            Assert.Equal(false, Field(component, "Dirty"));
            Assert.Equal(false, Property(component, "IsDeploying"));
            Assert.Equal("edited/image:next", Property(component, "DeploymentImage"));
            capture.Fail = false;
            await component.Refresh();
            Assert.Null(Field(component, "LoadError"));
            Assert.Equal(1, capture.DeployCount);
            Assert.Equal("Image update accepted.", Property(component, "ImageDeploymentMessage"));
        }, () => Task.FromResult<Resource?>(App()));
    }

    [Fact]
    public async Task FailedDeploymentRetainsDraftAndDoesNotReportSnapshotFailure()
    {
        await Render(async (renderer, capture) =>
        {
            await renderer.RenderComponentAsync<CapturedDeployment>(Parameters());
            var component = capture.Component!;
            SetProperty(component, "DeploymentImage", "edited/image:next");
            typeof(ApplicationDeployment).GetMethod("MarkDirty", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, null);
            capture.Deploy = () => Task.FromException<ResourceProcedureResult>(new Exception("private diagnostics"));
            await component.Deploy();
            Assert.Contains("could not request", (string)Property(component, "ImageDeploymentMessage")!);
            Assert.DoesNotContain("private diagnostics", (string)Property(component, "ImageDeploymentMessage")!);
            Assert.Equal(true, Field(component, "Dirty"));
            Assert.Null(Field(component, "LoadError"));
            Assert.Equal(false, Property(component, "IsDeploying"));
            Assert.Equal("edited/image:next", Property(component, "DeploymentImage"));
        }, () => Task.FromResult<Resource?>(App()));
    }

    [Fact]
    public async Task CapacityCountsOnlyRunningReplicas()
    {
        Resource Replica(string id, ResourceState? state) => App() with
        {
            Id = id, TypeId = "runtime.container", State = state,
            Attributes = new Dictionary<string, string> { [ResourceAttributeNames.RuntimeKind] = "containerReplica" }
        };
        var app = App() with
        {
            State = ResourceState.Degraded,
            Attributes = new Dictionary<string, string>
            {
                [ResourceAttributeNames.ContainerReplicasEnabled] = "true",
                [ResourceAttributeNames.ContainerReplicas] = "3"
            }
        };
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDeployment>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("1 of 3 replicas running", html);
            Assert.Contains("Needs attention", html);
            Assert.DoesNotContain("3 of 3 replicas running", html);
        }, () => Task.FromResult<Resource?>(app), new Capture
        {
            Children = [Replica("one", ResourceState.Running), Replica("two", ResourceState.Stopped), Replica("three", null)]
        });
    }

    private static Resource App() => new("app", "App", "Container app", "test", "local", ResourceState.Running,
        [], "1", DateTimeOffset.UtcNow, [], TypeId: "application.container-app");
    private static object? Property(object component, string name) => typeof(ApplicationDeployment).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static object? Field(object component, string name) => typeof(ApplicationDeployment).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static void SetProperty(object component, string name, object value) => typeof(ApplicationDeployment).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(component, value);
    private static ParameterView Parameters() => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "app" });

    private static async Task Render(Func<HtmlRenderer, Capture, Task> test, Func<Task<Resource?>> lookup, Capture? capture = null)
    {
        capture ??= new();
        capture.Lookup = lookup;
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(new UnsavedChangesState());
        services.AddSingleton(capture);
        services.AddSingleton(Create<IResourceManager>(capture));
        services.AddSingleton(Create<IResourceDeploymentManager>(capture));
        services.AddSingleton(Create<IResourceEventManager>(capture));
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
        public CapturedDeployment? Component;
        public Func<Task<Resource?>> Lookup = null!;
        public ResourceDeploymentRevision? Revision;
        public bool Fail;
        public int DeployCount;
        public IReadOnlyList<Resource> Children = [];
        public Func<Task<ResourceProcedureResult>> Deploy = () => Task.FromResult(ResourceProcedureResult.Completed("Accepted"));
        public Task<ResourceProcedureResult> UpdateImage() { DeployCount++; return Deploy(); }
    }
    public sealed class CapturedDeployment : ApplicationDeployment
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public Task Deploy() => (Task)typeof(ApplicationDeployment).GetMethod("DeployImage", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null)!;
        public Task Refresh() => (Task)typeof(ApplicationDeployment).GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null)!;
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture Capture = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => Capture.Lookup(),
            "UpdateResourceImageAsync" => Capture.UpdateImage(),
            "GetDeploymentRevisionAsync" => Task.FromResult(Capture.Revision),
            "ListResourceDeploymentsAsync" => Capture.Fail
                ? Task.FromException<IReadOnlyList<ResourceDeploymentRecord>>(new Exception("private diagnostics"))
                : Task.FromResult<IReadOnlyList<ResourceDeploymentRecord>>([]),
            "ListResourceEventsAsync" => Task.FromResult<IReadOnlyList<ResourceEvent>>([]),
            "ListResourceChildrenAsync" => Task.FromResult(Capture.Children),
            "GetResourceOperationCapabilitiesAsync" => Task.FromResult<IReadOnlyDictionary<string, ResourceOperationCapabilities>>(new Dictionary<string, ResourceOperationCapabilities> { ["app"] = ResourceOperationCapabilities.None("app") with { CanManage = true } }),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult(default(T)!);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => ValueTask.FromResult(default(T)!);
    }
}
