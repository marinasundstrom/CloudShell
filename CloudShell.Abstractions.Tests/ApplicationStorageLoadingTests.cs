using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Hosting.Components.Pages.Resources;
using CoreShell;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.Usage;
using CloudShell.Components;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers.UI.Shared.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class ApplicationStorageLoadingTests
{
    [Fact]
    public async Task PendingLookupShowsLoadingInsteadOfUnavailable()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async (renderer, _) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedStorage>(Parameters());
            Assert.Contains("Loading storage", rendered.ToHtmlString());
            Assert.DoesNotContain("Storage is unavailable", rendered.ToHtmlString());
            pending.SetResult(null);
            await rendered.QuiescenceTask;
            Assert.Contains("Storage is unavailable", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task FailedCatalogOffersRetryWithoutPrivateDiagnostics()
    {
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedStorage>(Parameters());
            Assert.Contains("Unable to load storage information", rendered.ToHtmlString());
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
            Assert.DoesNotContain("No mounted storage", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(App()), new() { Fail = true });
    }

    [Fact]
    public async Task FailedRefreshRetainsSnapshotThenRetryRecovers()
    {
        var state = new Capture();
        await Render(async (renderer, capture) =>
        {
            await renderer.RenderComponentAsync<CapturedStorage>(Parameters());
            var component = capture.Component!;
            var original = Property(component, "Application");
            Assert.NotNull(original);
            state.Fail = true;
            await component.Refresh();
            Assert.Same(original, Property(component, "Application"));
            Assert.NotNull(Field(component, "LoadError"));
            state.Fail = false;
            await component.Refresh();
            Assert.Null(Field(component, "LoadError"));
        }, () => Task.FromResult<Resource?>(App()), state);
    }

    [Fact]
    public async Task LateResponseCannotReplaceNewResourceSelection()
    {
        var pending = new TaskCompletionSource<Resource?>();
        var reads = 0;
        await Render(async (renderer, capture) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedStorage>(Parameters());
            capture.Component!.ResourceId = "other";
            await capture.Component.Refresh();
            pending.SetResult(App());
            await rendered.QuiescenceTask;
            Assert.Null(Property(capture.Component, "Application"));
        }, () => ++reads == 1 ? pending.Task : Task.FromResult<Resource?>(null));
    }

    [Fact]
    public async Task MountStatusAppearsOnceAndFiltersApplyBeforePaging()
    {
        var app = App() with
        {
            Attributes = new Dictionary<string, string>
            {
                [ResourceAttributeNames.VolumeMountMaterializationStatus] = "partial"
            }
        };
        var state = new Capture
        {
            Catalog = ResourceOrchestrationCatalogSnapshot.Empty with
            {
                Workloads = new Dictionary<string, ResourceWorkloadConfiguration>
                {
                    ["app"] = new(ResourceWorkloadKind.ContainerImage, "app", VolumeMounts:
                        Enumerable.Range(1, 7).Select(i => new ResourceVolumeMount(
                            $"volume-{i}", $"/data/{i}", i % 2 == 1, $"Archive {i}")).ToArray())
                }
            }
        };
        await Render(async (renderer, capture) =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedStorage>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Equal(2, html.Split("Partially active").Length);
            Assert.Contains("Next mounts", html);
            Assert.DoesNotContain("Archive 7", html);
            await capture.Component!.Filter(" archive 7 ", "Read-only");
            Assert.Contains("/data/7", rendered.ToHtmlString());
            Assert.DoesNotContain("Next mounts", rendered.ToHtmlString());
            await capture.Component.Filter("/data/7", "Read/write");
            Assert.Contains("No matching storage", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(app), state);
    }

    [Fact]
    public async Task LateMonitoringResultCannotReplaceNewVolumeUsage()
    {
        var pending = new TaskCompletionSource<ResourceMonitoringSnapshot?>();
        ResourceMonitoringSnapshot Snapshot(string id, int bytes) =>
            new(id, "preview", DateTimeOffset.UtcNow, [new("storage.volume.used", bytes, "bytes", DateTimeOffset.UtcNow)]);
        var state = new Capture
        {
            Monitoring = id => id == "old" ? pending.Task : Task.FromResult<ResourceMonitoringSnapshot?>(Snapshot(id, 500))
        };
        await Render(async (renderer, capture) =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedUsage>(
                ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "old" }));
            await capture.Usage!.SwitchTo("new");
            pending.SetResult(Snapshot("old", 100));
            await rendered.QuiescenceTask;
            Assert.Equal("new", ((ResourceMonitoringSnapshot)typeof(VolumeUsagePreview)
                .GetProperty("Snapshot", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(capture.Usage)!).ResourceId);
        }, () => Task.FromResult<Resource?>(App()), state);
    }

    [Fact]
    public async Task OwnedVolumesSeparateMountsFromDependenciesAndPageUsageReads()
    {
        var reads = new List<string>();
        var state = new Capture
        {
            Children = Enumerable.Range(1, 7).Select(i => App() with
            {
                Id = $"disk-{i}", Name = $"Disk {i}", ParentResourceId = "app", TypeId = "cloudshell.volume"
            }).ToArray(),
            Resources = [App() with { Id = "worker", Name = "Worker", DependsOn = ["disk-1", "disk-2"] }],
            Monitoring = id => { reads.Add(id); return Task.FromResult<ResourceMonitoringSnapshot?>(null); },
            Catalog = ResourceOrchestrationCatalogSnapshot.Empty with
            {
                Workloads = new Dictionary<string, ResourceWorkloadConfiguration>
                {
                    ["worker"] = new(ResourceWorkloadKind.ContainerImage, "worker",
                        VolumeMounts: [new ResourceVolumeMount("disk-1", "/archive", true)])
                }
            }
        };
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<StorageVolumes>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("7 total", html);
            Assert.Contains("1 with mounts", html);
            Assert.Contains("1 dependency only", html);
            Assert.Contains("5 unused", html);
            Assert.Contains("/archive", html);
            Assert.Contains("Worker", html);
            Assert.Contains("Next volumes", html);
            Assert.DoesNotContain("Configure", html);
            Assert.DoesNotContain("Add volume", html);
            Assert.Equal(5, reads.Count);
        }, () => Task.FromResult<Resource?>(App()), state);
    }

    [Fact]
    public async Task VolumeInventoryShowsProgressThenLocalFailureWithoutDiagnostics()
    {
        var pending = new TaskCompletionSource<Resource?>();
        await Render(async (renderer, _) =>
        {
            var rendered = renderer.BeginRenderingComponent<StorageVolumes>(Parameters());
            Assert.Contains("Loading volumes", rendered.ToHtmlString());
            Assert.DoesNotContain("Storage unavailable", rendered.ToHtmlString());
            pending.SetException(new Exception("private diagnostics"));
            await rendered.QuiescenceTask;
            Assert.Contains("Retry", rendered.ToHtmlString());
            Assert.DoesNotContain("private diagnostics", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Theory]
    [InlineData(null, "1 volume")]
    [InlineData("0", "1 volume")]
    [InlineData("7", "7 volumes")]
    public async Task StorageStatusCountsOwnedVolumesAndPreservesHigherProviderTotals(string? reported, string expected)
    {
        var attributes = new Dictionary<string, string>();
        if (reported is not null) attributes[ResourceAttributeNames.StorageVolumeCount] = reported;
        var storage = App() with { TypeId = "cloudshell.storage", Attributes = attributes };
        var state = new Capture
        {
            Children =
            [
                App() with { Id = "disk", TypeId = "cloudshell.volume", ParentResourceId = "app" },
                App() with { Id = "other", ParentResourceId = "app" }
            ]
        };
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<LocalStorageOverview>(Parameters());
            Assert.Contains(expected, rendered.ToHtmlString());
            Assert.Contains("Blocked while volumes exist", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(storage), state);
    }

    [Fact]
    public async Task FailedConsumerLookupLeavesVolumeStatusAndUsageVisible()
    {
        var disk = App() with
        {
            TypeId = "cloudshell.volume",
            Attributes = new Dictionary<string, string> { [ResourceAttributeNames.VolumeMaxSizeBytes] = "1024" }
        };
        var state = new Capture
        {
            Fail = true,
            Resources = [disk],
            Monitoring = _ => Task.FromResult<ResourceMonitoringSnapshot?>(null)
        };
        await Render(async (renderer, _) =>
        {
            var rendered = await renderer.RenderComponentAsync<VolumeOverview>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("1 KB (1024 bytes)", html);
            Assert.Contains("Usage unavailable", html);
            Assert.Contains("Consumers could not be loaded", html);
            Assert.Contains("Retry", html);
            Assert.DoesNotContain("private diagnostics", html);
            Assert.DoesNotContain("No consumers", html);
        }, () => Task.FromResult<Resource?>(disk), state);
    }

    private static Resource App() => new("app", "App", "Container app", "test", "local", ResourceState.Running,
        [], "1", DateTimeOffset.UtcNow, [], TypeId: "application.container-app");
    private static object? Property(object component, string name) => typeof(ApplicationStorage).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static object? Field(object component, string name) => typeof(ApplicationStorage).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component);
    private static ParameterView Parameters() => ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "app" });

    private static async Task Render(Func<HtmlRenderer, Capture, Task> test, Func<Task<Resource?>> lookup, Capture? capture = null)
    {
        capture ??= new();
        capture.Lookup = lookup;
        var services = new ServiceCollection();
        services.AddLogging(); services.AddLocalization(); services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(capture);
        services.AddSingleton(Create<ICloudShellAuthorizationService>(capture));
        services.AddSingleton(Create<ICoreShellRouteService>(capture));
        services.AddSingleton(Create<IResourceManager>(capture));
        services.AddSingleton(Create<IResourceMonitoringManager>(capture));
        services.AddSingleton(Create<IUsageManager>(capture));
        services.AddSingleton(Create<IResourceOrchestrationCatalog>(capture));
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
        public CapturedStorage? Component;
        public CapturedUsage? Usage;
        public ResourceOrchestrationCatalogSnapshot Catalog = ResourceOrchestrationCatalogSnapshot.Empty;
        public Func<string, Task<ResourceMonitoringSnapshot?>> Monitoring = null!;
        public Func<Task<Resource?>> Lookup = null!;
        public IReadOnlyList<Resource> Children = [];
        public IReadOnlyList<Resource> Resources = [];
        public bool Fail;
    }
    public sealed class CapturedUsage : VolumeUsagePreview
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Usage = this; }
        public Task SwitchTo(string id)
        {
            ResourceId = id;
            return OnParametersSetAsync();
        }
    }
    public sealed class CapturedStorage : ApplicationStorage
    {
        [Inject] public Capture Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
        public Task Filter(string query, string access)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(ApplicationStorage).GetProperty("Search", flags)!.SetValue(this, query);
            typeof(ApplicationStorage).GetProperty("AccessFilter", flags)!.SetValue(this, access);
            return InvokeAsync(StateHasChanged);
        }
        public Task Refresh() => (Task)typeof(ApplicationStorage).GetMethod("RefreshAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(this, null)!;
    }
    public class ManagerProxy : DispatchProxy
    {
        public Capture Capture = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "GetResourceAsync" => Capture.Lookup(),
            "GetSnapshotAsync" => Capture.Fail
                ? Task.FromException<ResourceOrchestrationCatalogSnapshot>(new Exception("private diagnostics"))
                : Task.FromResult(Capture.Catalog),
            "GetResourceMonitoringAsync" => Capture.Monitoring((string)args![0]!),
            "ListUsageSamplesAsync" => Task.FromResult<IReadOnlyList<UsageSample>>([]),
            "ListResourcesAsync" => Task.FromResult(Capture.Resources),
            "ListResourceChildrenAsync" => Task.FromResult(Capture.Children),
            "GetResourceGroupForResourceAsync" => Task.FromResult<ResourceGroup?>(null),
            "ListResourceGroupsAsync" => Task.FromResult<IReadOnlyList<ResourceGroup>>([]),
            "HasPermission" or "CanAccessResource" => false,
            "ResolveTargetAsync" => Task.FromResult(new CoreShellResolvedTarget((CoreShellTarget)args![0]!, "#")),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new InvalidOperationException();
    }
}
