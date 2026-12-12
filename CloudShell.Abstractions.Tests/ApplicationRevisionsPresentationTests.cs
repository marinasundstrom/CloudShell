using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers.UI.ContainerApplication.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ApplicationRevisionsPresentationTests
{
    [Fact]
    public async Task InitialLookupShowsLoadingInsteadOfMissingResource()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<ApplicationRevisions>(Parameters());
            Assert.Contains("Loading revisions", rendered.ToHtmlString());
            Assert.DoesNotContain("revisions are unavailable", rendered.ToHtmlString());
            pending.SetResult(null);
            await rendered.QuiescenceTask;
            Assert.Contains("revisions are unavailable", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task FailedHistoryOffersRetryWithoutClaimingNoRevisions()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<ApplicationRevisions>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Unable to load revisions", html);
            Assert.Contains("Retry", html);
            Assert.DoesNotContain("No revisions recorded", html);
            Assert.DoesNotContain("private deployment diagnostics", html);
        }, () => Task.FromResult<Resource?>(App()), failHistory: true);
    }

    [Fact]
    public async Task ObservedReplicasAreNotPresentedAsAnActiveDeployment()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<ApplicationRevisions>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Observed replicas", html);
            Assert.Contains("Observed 3 replicas; 1 running.", html);
            Assert.Contains("No deployment record.", html);
            Assert.Contains("Not recorded", html);
            Assert.DoesNotContain("Active revision inferred", html);
            Assert.DoesNotContain("3 running replicas", html);
        }, () => Task.FromResult<Resource?>(App()), children:
        [Replica("one", ResourceState.Running), Replica("two", ResourceState.Stopped), Replica("three", null)]);
    }

    [Fact]
    public async Task SuccessfulEmptyHistoryUsesEmptyState()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<ApplicationRevisions>(Parameters());
            Assert.Contains("No revisions recorded", rendered.ToHtmlString());
            Assert.DoesNotContain("Unable to load", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(App()));
    }

    [Fact]
    public async Task FailedHistoryWithoutRevisionIdDoesNotBecomeCurrent()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<ApplicationRevisions>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("No active revision", html);
            Assert.Contains("Failed revision", html);
            Assert.DoesNotContain("Observed replicas", html);
        }, () => Task.FromResult<Resource?>(App()), records:
        [new("failed", "local", "app", "service", "", ResourceOrchestratorDeploymentStatus.Failed, DateTimeOffset.UtcNow)]);
    }

    [Fact]
    public async Task SupersededDeploymentDoesNotDisplaceActiveRevisionAndHistoryIsPaged()
    {
        var now = DateTimeOffset.UtcNow;
        var records = Enumerable.Range(1, 7).Select(i => new ResourceDeploymentRecord(
            $"deployment-{i}", "local", "app", "service", $"runtime-{i}",
            ResourceOrchestratorDeploymentStatus.Active, now.AddMinutes(-i),
            EnvironmentRevisionNumber: i, EnvironmentRevisionStatus: i == 7
                ? ResourceOrchestratorRevisionStatus.Active : ResourceOrchestratorRevisionStatus.Superseded)).ToArray();
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<ApplicationRevisions>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Revision 7", html[..html.IndexOf("Revision history", StringComparison.Ordinal)]);
            Assert.Contains("Next revisions", html);
            Assert.Contains("Previous revision", html);
            Assert.Contains("runtime-5", html);
            Assert.DoesNotContain("runtime-6", html);
        }, () => Task.FromResult<Resource?>(App()), records: records);
    }

    private static Resource App() => new("app", "App", "Container app", "test", "local", ResourceState.Running,
        [], "1", DateTimeOffset.UtcNow, [], TypeId: "application.container-app");
    private static Resource Replica(string id, ResourceState? state) => App() with
    {
        Id = id, TypeId = "runtime.container", State = state,
        Attributes = new Dictionary<string, string> { [ResourceAttributeNames.RuntimeKind] = "containerReplica" }
    };
    private static ParameterView Parameters() => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "app" });
    private static async Task Render(Func<HtmlRenderer, Task> test, Func<Task<Resource?>> lookup,
        bool failHistory = false, IReadOnlyList<Resource>? children = null, IReadOnlyList<ResourceDeploymentRecord>? records = null)
    {
        var resources = DispatchProxy.Create<IResourceManager, EventBrokerStreamLoadingTests.ManagerProxy>();
        var proxy = (EventBrokerStreamLoadingTests.ManagerProxy)(object)resources;
        proxy.Lookup = lookup;
        proxy.Children = children ?? [];
        var deployments = DispatchProxy.Create<IResourceDeploymentManager, DeploymentProxy>();
        ((DeploymentProxy)(object)deployments).Fail = failHistory;
        ((DeploymentProxy)(object)deployments).Records = records ?? [];
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(resources); services.AddSingleton(deployments);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }
    public class DeploymentProxy : DispatchProxy
    {
        public bool Fail;
        public IReadOnlyList<ResourceDeploymentRecord> Records = [];
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "ListResourceDeploymentsAsync" => Fail
                ? Task.FromException<IReadOnlyList<ResourceDeploymentRecord>>(new Exception("private deployment diagnostics"))
                : Task.FromResult(Records),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
