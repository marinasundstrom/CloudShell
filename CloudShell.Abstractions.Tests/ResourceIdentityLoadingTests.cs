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

public sealed class ResourceIdentityLoadingTests
{
    [Fact]
    public async Task GrantsSeparateTargetsAndSourcesWithIndependentPaging()
    {
        var state = new Capture
        {
            Inbound = [new(ResourcePrincipalReference.ForResourceIdentity("api", "orders-client"), "store", "read-settings")],
            Outbound = Enumerable.Range(1, 6).Select(i =>
                new ResourcePermissionGrant(ResourcePrincipalReference.ForResourceIdentity("store"), $"vault-{i}", $"read-secret-{i}")).ToArray()
        };
        await Render(state, async renderer =>
        {
            var html = (await renderer.RenderComponentAsync<CapturedIdentity>(Parameters())).ToHtmlString();
            Assert.Contains("Access to other resources", html);
            Assert.Contains("Target resource", html);
            Assert.Contains("vault-1/identity", html);
            Assert.Contains("Default identity", html);
            Assert.Contains("Next grants", html);
            Assert.DoesNotContain("vault-6/identity", html);
            Assert.Contains("Access to this resource", html);
            Assert.Contains("Source resource", html);
            Assert.Contains("api/identity", html);
            Assert.Contains("orders-client", html);
            Assert.Contains("read-settings", html);
            Assert.DoesNotContain("Revoke", html);
        });
    }

    [Fact]
    public async Task InitialFailureStaysLocalAndCanBeRetried()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedIdentity>(Parameters());
            Assert.Contains("Loading identity", rendered.ToHtmlString());
            Assert.DoesNotContain("Resource not found", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await rendered.QuiescenceTask;
            Assert.Contains("Identity could not be loaded", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters());
            Assert.Contains("Resource identity", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task RefreshFailureKeepsSnapshotAndCoalescesPendingReads()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedIdentity>(Parameters());
            Assert.Contains("Default identity", rendered.ToHtmlString());
            var pending = new TaskCompletionSource();
            state.Read = () => pending.Task;
            var refresh = state.Component!.SetParametersAsync(Parameters());
            await state.Component.SetParametersAsync(Parameters());
            Assert.Equal(2, state.Reads);
            Assert.Contains("Refreshing identity", rendered.ToHtmlString());
            Assert.Contains("Default identity", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await refresh;
            Assert.Contains("Default identity", rendered.ToHtmlString());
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
            var rendered = renderer.BeginRenderingComponent<CapturedIdentity>(Parameters());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters("other"));
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Equal("other", ((Resource)state.Component.GetResource()!).Id);
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task FailedGrantReadDoesNotPublishPartialResourceSnapshot()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedIdentity>(Parameters());
            var original = state.Component!.GetResource();
            state.FailGrants = true;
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
            var rendered = renderer.BeginRenderingComponent<CapturedIdentity>(Parameters());
            state.Component!.Dispose();
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Null(state.Component.GetResource());
        });
    }

    [Fact]
    public async Task ProvisioningStatusFailureStaysLocalAndCanBeRetried()
    {
        var state = new Capture { FailStatus = true };
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedIdentity>(Parameters());
            Assert.Contains("Resource identity", rendered.ToHtmlString());
            Assert.Contains("Identity provisioning status could not be loaded", rendered.ToHtmlString());
            Assert.Contains("role=\"alert\"", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
            state.FailStatus = false;
            await state.Component!.SetParametersAsync(Parameters());
            Assert.Contains("No provisioning status", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task IdentityChangesAreBlockedWhileSnapshotIsLoadingOrFailed()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedIdentity>(Parameters());
            var pending = new TaskCompletionSource();
            state.Read = () => pending.Task;
            var refresh = state.Component!.SetParametersAsync(Parameters());
            await state.Component.ChangeIdentity();
            Assert.Equal(0, state.Changes);
            pending.SetException(new Exception("private details"));
            await refresh;
            await state.Component.ChangeIdentity();
            Assert.Equal(0, state.Changes);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OldIdentityChangeCannotPublishIntoNewResource(bool fail)
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Change = () => pending.Task };
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedIdentity>(Parameters());
            var operation = state.Component!.ChangeIdentity();
            await state.Component.SetParametersAsync(Parameters("other"));
            var reads = state.Reads;
            if (fail) pending.SetException(new Exception("private details"));
            else pending.SetResult();
            await operation;
            Assert.Equal("other", ((Resource)state.Component.GetResource()!).Id);
            Assert.Null(state.Component.GetMessage());
            Assert.Equal(reads, state.Reads);
        });
    }

    private static ParameterView Parameters(string id = "store") => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = id });
    private static async Task Render(Capture state, Func<HtmlRenderer, Task> test)
    {
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.Configure<ResourceManagerUiOptions>(_ => { });
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(state);
        var manager = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        ((ManagerProxy)(object)manager).State = state;
        services.AddSingleton(manager);
        services.AddSingleton(DispatchProxy.Create<ICoreShellRouteService, TestRoutes>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }
    public sealed class CapturedIdentity : GeneratedResourceIdentity
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public Task ChangeIdentity() => (Task)typeof(GeneratedResourceIdentity).GetMethod("SetIdentityEnabled", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(this, [true])!;
        public object? GetMessage() => typeof(GeneratedResourceIdentity).GetProperty("ProcedureMessage", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(this);
        public object? GetResource() => typeof(GeneratedResourceIdentity).GetProperty("Resource", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(this);
    }
    public sealed class Capture
    {
        public CapturedIdentity? Component;
        public Func<Task> Read = () => Task.CompletedTask;
        public int Reads;
        public int Changes;
        public Func<Task> Change = () => Task.CompletedTask;
        public Task SetIdentity() { Changes++; return Change(); }
        public IReadOnlyList<ResourcePermissionGrant> Inbound = [];
        public IReadOnlyList<ResourcePermissionGrant> Outbound = [];
        public bool FailGrants;
        public bool FailStatus;
        public async Task<Resource?> Get(string id)
        {
            Reads++;
            await Read();
            return new Resource(id, id, "Configuration Store", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, [], Identity: ResourceIdentityBinding.RequireIdentity());
        }
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture State = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "SetResourceIdentityAsync" => State.SetIdentity(),
            "GetResourceAsync" => State.Get((string)args![0]!),
            "ListResourcesAsync" => Task.FromResult<IReadOnlyList<Resource>>([]),
            "QueryResourcePrincipalsAsync" => Task.FromResult<IReadOnlyList<ResourcePrincipal>>([]),
            "ListResourcePermissionGrantsAsync" => State.FailGrants
                ? Task.FromException<IReadOnlyList<ResourcePermissionGrant>>(new Exception("private details"))
                : Task.FromResult(((ResourcePermissionGrantQuery)args![0]!).Principal is null ? State.Inbound : State.Outbound),
            "GetResourceIdentityProvisioningStatusAsync" => State.FailStatus
                ? Task.FromException<ResourceIdentityProvisioningStatusResult>(new Exception("private details"))
                : Task.FromResult(new ResourceIdentityProvisioningStatusResult("test", [])),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    public class TestRoutes : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            Task.FromResult(new CoreShellResolvedTarget((CoreShellTarget)args![0]!, "#"));
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
