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

public sealed class AccessControlLoadingTests
{
    [Fact]
    public async Task AssignedPermissionsAreDistinctSortedAndPagedPerGrant()
    {
        var principal = new ResourcePrincipalReference(ResourcePrincipalKind.External, "operator");
        var state = new Capture
        {
            Grants = Enumerable.Range(1, 6).Reverse().Select(i => new ResourcePermissionGrant(principal, "store", $"read-{i}"))
                .Append(new(principal, "store", "READ-1")).ToArray()
        };
        await Render(state, async renderer =>
        {
            var html = (await renderer.RenderComponentAsync<CapturedAccess>(Parameters())).ToHtmlString();
            Assert.Contains("Search grants", html);
            Assert.Contains("Filter by permission", html);
            Assert.Contains("Next grants", html);
            Assert.Contains("read-5", html);
            Assert.DoesNotContain("READ-1", html);
            Assert.Equal(5, html.Split(">Revoke<").Length - 1);
        });
    }

    [Fact]
    public async Task InitialFailureStaysLocalAndCanBeRetried()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Read = () => pending.Task };
        await Render(state, async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedAccess>(Parameters());
            Assert.Contains("Loading access control", rendered.ToHtmlString());
            Assert.DoesNotContain("Resource not found", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await rendered.QuiescenceTask;
            Assert.Contains("Access control could not be loaded", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private details", rendered.ToHtmlString());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters());
            Assert.Contains("Assigned principals", rendered.ToHtmlString());
            Assert.Contains("aria-label=\"Permission\"", rendered.ToHtmlString());
            Assert.Contains("aria-label=\"Search principals\"", rendered.ToHtmlString());
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task RefreshFailureKeepsSnapshotAndCoalescesPendingReads()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedAccess>(Parameters());
            Assert.Contains("read-test", rendered.ToHtmlString());
            var pending = new TaskCompletionSource();
            state.Read = () => pending.Task;
            var refresh = state.Component!.SetParametersAsync(Parameters());
            await state.Component.SetParametersAsync(Parameters());
            Assert.Equal(2, state.Reads);
            Assert.Contains("Refreshing access control", rendered.ToHtmlString());
            Assert.Contains("read-test", rendered.ToHtmlString());
            pending.SetException(new Exception("private details"));
            await refresh;
            Assert.Contains("read-test", rendered.ToHtmlString());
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
            var rendered = renderer.BeginRenderingComponent<CapturedAccess>(Parameters());
            state.Read = () => Task.CompletedTask;
            await state.Component!.SetParametersAsync(Parameters("other"));
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Equal("other", ((Resource)state.Component.GetResource()!).Id);
            Assert.DoesNotContain("could not be loaded", rendered.ToHtmlString());
        });
    }

    [Fact]
    public async Task FailedEffectivenessReadDoesNotPublishPartialResourceSnapshot()
    {
        var state = new Capture();
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedAccess>(Parameters());
            var original = state.Component!.GetResource();
            state.FailStatuses = true;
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
            var rendered = renderer.BeginRenderingComponent<CapturedAccess>(Parameters());
            state.Component!.Dispose();
            pending.SetResult();
            await rendered.QuiescenceTask;
            Assert.Null(state.Component.GetResource());
        });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task OldCommandCannotChangeReturnedResourceOrClearNewCommand(bool grant, bool fail)
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Command = () => pending.Task };
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedAccess>(Parameters());
            var component = state.Component!;
            var oldCommand = component.RunCommand(grant);
            Assert.Single(state.Targets);
            await component.SetParametersAsync(Parameters("other"));
            await component.SetParametersAsync(Parameters());
            var newPending = new TaskCompletionSource();
            state.Command = () => newPending.Task;
            var newCommand = component.RunCommand(grant);
            var reads = state.Reads;
            if (fail) pending.SetException(new Exception("private details"));
            else pending.SetResult();
            await oldCommand;
            Assert.Null(component.ReadProperty("ProcedureMessage"));
            Assert.True(component.IsCommandBusy(grant));
            Assert.Equal(reads, state.Reads);
            newPending.SetResult();
            await newCommand;
            Assert.False(component.IsCommandBusy(grant));
            Assert.Contains(grant ? "assigned" : "revoked", (string)component.ReadProperty("ProcedureMessage")!);
            Assert.Equal(reads + 1, state.Reads);
            Assert.All(state.Targets, target => Assert.Equal("store", target));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CommandsAreSerializedAndDisposedCompletionsAreIgnored(bool grant)
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Command = () => pending.Task };
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedAccess>(Parameters());
            var component = state.Component!;
            var command = component.RunCommand(grant);
            await component.RunCommand(!grant);
            Assert.Single(state.Targets);
            component.Dispose();
            pending.SetResult();
            await command;
            Assert.Null(component.ReadProperty("ProcedureMessage"));
            Assert.Equal(1, state.Reads);
        });
    }

    [Fact]
    public async Task FailedGrantKeepsDraftAndSuccessfulRetryClearsIt()
    {
        var pending = new TaskCompletionSource();
        var state = new Capture { Command = () => pending.Task };
        await Render(state, async renderer =>
        {
            await renderer.RenderComponentAsync<CapturedAccess>(Parameters());
            var command = state.Component!.RunCommand(true);
            Assert.True(state.Changes.IsBusy);
            pending.SetException(new InvalidOperationException());
            await command;
            Assert.False(state.Changes.IsBusy);
            Assert.True(state.Changes.HasChanges);
            state.Command = () => Task.CompletedTask;
            await state.Component.RunCommand(true);
            Assert.False(state.Changes.HasChanges);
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
        services.AddSingleton(state.Changes);
        var manager = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        ((ManagerProxy)(object)manager).State = state;
        services.AddSingleton(manager);
        services.AddSingleton(DispatchProxy.Create<ICoreShellRouteService, UnusedRoutes>());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }
    public sealed class CapturedAccess : GeneratedResourceAccessControl
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public object? ReadProperty(string name) => typeof(GeneratedResourceAccessControl).GetProperty(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(this);
        public bool IsCommandBusy(bool grant) => grant ? (bool)ReadProperty("GrantingPermission")! : ReadProperty("RevokingPermissionKey") is not null;
        public Task RunCommand(bool grant)
        {
            var type = typeof(GeneratedResourceAccessControl);
            if (grant)
            {
                var options = (System.Collections.IEnumerable)ReadProperty("PrincipalOptions")!;
                var principal = options.Cast<object>().First();
                type.GetProperty("SelectedPrincipal", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(this, principal);
                type.GetProperty("SelectedPermission", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(this, "read-test");
            }
            return (Task)type.GetMethod(grant ? "GrantPermission" : "RevokePermission", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(this,
                grant ? null : [new ResourcePrincipalReference(ResourcePrincipalKind.External, "test-user"), "read-test"])!;
        }
        public object? GetResource() => typeof(GeneratedResourceAccessControl).GetProperty("Resource", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(this);
    }
    public sealed class Capture
    {
        public CloudShell.Components.UnsavedChangesState Changes { get; } = new();
        public CapturedAccess? Component;
        public Func<Task> Read = () => Task.CompletedTask;
        public int Reads;
        public Func<Task> Command = () => Task.CompletedTask;
        public List<string> Targets = [];
        public Task Execute(string target) { Targets.Add(target); return Command(); }
        public IReadOnlyList<ResourcePermissionGrant> Grants = [new(new(ResourcePrincipalKind.External, "test-user"), "store", "read-test")];
        public bool FailStatuses;
        public async Task<Resource?> Get(string id)
        {
            Reads++;
            await Read();
            return new Resource(id, id, "Configuration Store", "test", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, []);
        }
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture State = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GrantResourcePermissionAsync" => State.Execute(((GrantResourcePermissionCommand)args![0]!).TargetResourceId),
            "RevokeResourcePermissionAsync" => State.Execute(((RevokeResourcePermissionCommand)args![0]!).TargetResourceId),
            "GetResourceAsync" => State.Get((string)args![0]!),
            "ListResourcesAsync" => Task.FromResult<IReadOnlyList<Resource>>([]),
            "QueryResourcePrincipalsAsync" => Task.FromResult<IReadOnlyList<ResourcePrincipal>>([new(new(ResourcePrincipalKind.External, "test-user"), "Test user")]),
            "ListResourcePermissionGrantsAsync" => Task.FromResult(State.Grants),
            "ListResourcePermissionGrantStatusesAsync" => State.FailStatuses
                ? Task.FromException<IReadOnlyList<ResourcePermissionGrantStatus>>(new Exception("private details"))
                : Task.FromResult<IReadOnlyList<ResourcePermissionGrantStatus>>([]),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    public class UnusedRoutes : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => throw new NotSupportedException(method?.Name);
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
