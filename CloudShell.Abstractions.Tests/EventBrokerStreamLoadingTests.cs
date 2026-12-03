using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI.EventBroker.Pages;
using CloudShell.Abstractions.Authorization;
using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class EventBrokerStreamLoadingTests
{
    [Fact]
    public async Task PendingLookupDoesNotClaimResourceIsUnavailable()
    {
        var pending = new TaskCompletionSource<Resource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Render(async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<EventBrokerStreams>(Parameters());
            Assert.Contains("Loading streams", rendered.ToHtmlString());
            Assert.DoesNotContain("unavailable", rendered.ToHtmlString());
            pending.SetResult(null);
            await rendered.QuiescenceTask;
            Assert.Contains("Event Broker is unavailable", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task FailedLookupOffersRetryWithoutExposingExceptionDetails()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<EventBrokerStreams>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Unable to load streams", html);
            Assert.Contains("Retry", html);
            Assert.DoesNotContain("No retained events", html);
            Assert.DoesNotContain("private provider diagnostics", html);
        }, () => Task.FromException<Resource?>(new InvalidOperationException("private provider diagnostics")));
    }

    [Fact]
    public async Task LateLookupCannotReplaceNewResourceSelection()
    {
        var pending = new TaskCompletionSource<Resource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        var proxy = (ManagerProxy)(object)manager;
        proxy.Lookup = () => pending.Task;
        var component = new EventBrokerStreams();
        var type = typeof(EventBrokerStreams);
        PropertyInfo Property(string name) => type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        Property("ResourceManager").SetValue(component, manager);
        Property("ResourceId").SetValue(component, "events:first");
        Task Load() => (Task)type.GetMethod("LoadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, null)!;
        var firstLoad = Load();
        var second = Broker("events:second");
        Property("ResourceId").SetValue(component, second.Id);
        proxy.Lookup = () => Task.FromResult<Resource?>(second);
        await Load();
        pending.SetResult(Broker("events:first"));
        await firstLoad;
        Assert.Same(second, Property("Resource").GetValue(component));
    }

    private static Resource Broker(string id) => new(id, id, "Event Broker", "test", "local",
        ResourceState.Running, [], "1", DateTimeOffset.UtcNow, []);

    private static ParameterView Parameters() => ParameterView.FromDictionary(
        new Dictionary<string, object?> { ["ResourceId"] = "events:broker" });

    private static async Task Render(Func<HtmlRenderer, Task> test, Func<Task<Resource?>> lookup)
    {
        var manager = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        ((ManagerProxy)(object)manager).Lookup = lookup;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJsRuntime>();
        services.AddSingleton(manager);
        services.AddSingleton<ICloudShellAuthorizationService, AllowAccess>();
        services.Configure<CloudShellAuthenticationOptions>(options => options.Enabled = false);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }

    public class ManagerProxy : DispatchProxy
    {
        public Func<Task<Resource?>> Lookup { get; set; } = null!;
        public IReadOnlyList<Resource> Children { get; set; } = [];
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => Lookup(),
            "ListResourceChildrenAsync" => Task.FromResult(Children),
            "ListResourcesAsync" => Task.FromResult<IReadOnlyList<Resource>>([]),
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

    private sealed class PrerenderJsRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("No JavaScript during prerender.");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
