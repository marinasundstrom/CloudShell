using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI.SqlServer.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;

namespace CloudShell.Abstractions.Tests;

public sealed class SqlDatabaseLoadingTests
{
    [Fact]
    public async Task DatabaseFiltersApplyBeforePagingAndSurviveRefreshOnlyOnTheSameServer()
    {
        var server = Server();
        ManagerProxy proxy = null!;
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDatabases>(Parameters());
            var component = proxy.Component!;
            var type = typeof(SqlServerDatabases);
            void Set(string name, string value) =>
                type.GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(component, value);

            Assert.Contains("Next databases", rendered.ToHtmlString());
            Assert.DoesNotContain("Zulu", rendered.ToHtmlString());
            Set("Search", "  SQL:LAST ");
            Set("StateFilter", "Not reported");
            await component.SetParametersAsync(Parameters());
            Assert.Contains("Zulu", rendered.ToHtmlString());
            Assert.Contains("1 of 6 databases", rendered.ToHtmlString());
            Set("StateFilter", "Unknown");
            await component.SetParametersAsync(Parameters());
            Assert.Contains("No matching databases", rendered.ToHtmlString());
            server = server with { Id = "sql:second" };
            proxy.Children = [Database(server.Id)];
            await component.SetParametersAsync(ParameterView.FromDictionary(
                new Dictionary<string, object?> { ["ResourceId"] = server.Id }));
            Assert.Contains("Orders", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(server), configured =>
        {
            proxy = configured;
            proxy.Children = [
                .. Enumerable.Range(1, 5).Select(i => Database(server.Id) with { Id = $"sql:{i}", Name = $"Orders{i}" }),
                Database(server.Id) with { Id = "sql:last", Name = "Zulu", State = null }
            ];
        });
    }

    [Theory]
    [InlineData("unknown", true, false)]
    [InlineData("unreported", false, true)]
    [InlineData("invalid", true, true)]
    public async Task DashboardFilterDistinguishesMissingStateFromUnknownAndCanBeCleared(
        string query, bool showUnknown, bool showMissing)
    {
        var server = Server();
        ManagerProxy proxy = null!;
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDatabases>(Parameters());
            var component = proxy.Component!;
            var type = typeof(SqlServerDatabases);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            type.GetProperty("StateQuery", flags)!.SetValue(component, query);
            await component.SetParametersAsync(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Equal(showUnknown, html.Contains("Analytics"));
            Assert.Equal(showMissing, html.Contains("Reporting"));

            type.GetMethod("ClearFilters", flags)!.Invoke(component, null);
            await component.SetParametersAsync(Parameters());
            Assert.Contains("Analytics", rendered.ToHtmlString());
            Assert.Contains("Reporting", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(server), configured =>
        {
            proxy = configured;
            proxy.Children = [
                Database(server.Id) with { Id = "db:1", Name = "Analytics", State = ResourceState.Unknown },
                Database(server.Id) with { Id = "db:2", Name = "Reporting", State = null }
            ];
        });
    }

    [Fact]
    public async Task PendingLookupDoesNotClaimResourceIsUnavailable()
    {
        var pending = new TaskCompletionSource<Resource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Render(async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<SqlServerDatabases>(Parameters());
            Assert.Contains("Loading databases", rendered.ToHtmlString());
            Assert.DoesNotContain("unavailable", rendered.ToHtmlString());
            pending.SetResult(null);
            await rendered.QuiescenceTask;
            Assert.Contains("SQL Server is unavailable", rendered.ToHtmlString());
        }, () => pending.Task);
    }

    [Fact]
    public async Task FailedLookupOffersRetryWithoutExposingExceptionDetails()
    {
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<SqlServerDatabases>(Parameters());
            var html = rendered.ToHtmlString();
            Assert.Contains("Unable to load databases", html);
            Assert.Contains("Retry", html);
            Assert.DoesNotContain("No databases", html);
            Assert.DoesNotContain("private provider diagnostics", html);
        }, () => Task.FromException<Resource?>(new InvalidOperationException("private provider diagnostics")));
    }

    [Fact]
    public async Task FailedRefreshPreservesPreviouslyLoadedRows()
    {
        var manager = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        var proxy = (ManagerProxy)(object)manager;
        var server = new Resource("sql:server", "Server", "SQL", "test", "local", ResourceState.Running,
            [], "1", DateTimeOffset.UtcNow, [], TypeId: SqlServerResourceTypeProvider.ResourceTypeId.ToString());
        proxy.Lookup = () => Task.FromResult<Resource?>(server);
        proxy.Children = [new Resource("sql:database", "Orders", "SQL", "test", "local", ResourceState.Running,
            [], "1", DateTimeOffset.UtcNow, [], ParentResourceId: server.Id,
            TypeId: SqlDatabaseResourceTypeProvider.ResourceTypeId.ToString())];
        var component = new SqlServerDatabases();
        var type = typeof(SqlServerDatabases);
        PropertyInfo Property(string name) => type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        Property("ResourceManager").SetValue(component, manager);
        Property("Logger").SetValue(component, Microsoft.Extensions.Logging.Abstractions.NullLogger<SqlServerDatabases>.Instance);
        Property("ResourceId").SetValue(component, server.Id);
        Task Refresh() => (Task)type.GetMethod("RefreshDatabasesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, null)!;
        await Refresh();
        var rows = Property("DatabaseRows").GetValue(component);
        Assert.Single((System.Collections.IEnumerable)rows!);
        proxy.Lookup = () => Task.FromException<Resource?>(new InvalidOperationException("Provider offline"));
        await Refresh();
        Assert.Same(rows, Property("DatabaseRows").GetValue(component));
        Assert.NotNull(Property("Error").GetValue(component));
        Assert.False((bool)Property("IsLoading").GetValue(component)!);
    }

    [Fact]
    public async Task RefreshRetainsSummaryAndRowsWithSharedBusyIndicatorAndCoalescesPolling()
    {
        var server = Server();
        var pending = new TaskCompletionSource<Resource?>();
        ManagerProxy proxy = null!;
        await Render(async renderer =>
        {
            var rendered = await renderer.RenderComponentAsync<CapturedDatabases>(Parameters());
            var before = rendered.ToHtmlString();
            Assert.Contains("1 database is attached", before);
            Assert.Contains("data-stack=\"narrow\"", before);
            foreach (var label in new[] { "Database", "Provisioning", "State" })
            {
                Assert.Matches($"<th scope=\"col\"[^>]*>{label}</th>", before);
                Assert.Contains($"aria-hidden=\"true\">{label}</div>", before);
            }
            var reads = 0;
            proxy.Lookup = () => { reads++; return pending.Task; };
            var refresh = proxy.Component!.SetParametersAsync(Parameters());
            var during = rendered.ToHtmlString();
            Assert.Contains("aria-busy=\"true\"", during);
            Assert.Contains("Refreshing Databases", during);
            Assert.Contains("1 database is attached", during);
            Assert.Contains("Orders", during);
            Assert.Equal(before.Split("<section").Length, during.Split("<section").Length);
            await proxy.Component.SetParametersAsync(Parameters());
            Assert.Equal(1, reads);
            pending.SetResult(server);
            await refresh;
            Assert.DoesNotContain("aria-busy=\"true\"", rendered.ToHtmlString());
        }, () => Task.FromResult<Resource?>(server), configured =>
        {
            proxy = configured;
            proxy.Children = [Database(server.Id)];
        });
    }

    [Fact]
    public async Task DisposedPanelIgnoresPendingResponse()
    {
        var pending = new TaskCompletionSource<Resource?>();
        ManagerProxy proxy = null!;
        await Render(async renderer =>
        {
            var rendered = renderer.BeginRenderingComponent<CapturedDatabases>(Parameters());
            proxy.Component!.Dispose();
            pending.SetResult(Server());
            await rendered.QuiescenceTask;
            var server = typeof(SqlServerDatabases).GetProperty("Server", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(proxy.Component);
            Assert.Null(server);
        }, () => pending.Task, configured => proxy = configured);
    }

    private static Resource Server() => new("sql:server", "Server", "SQL", "test", "local", ResourceState.Running,
        [], "1", DateTimeOffset.UtcNow, [], TypeId: SqlServerResourceTypeProvider.ResourceTypeId.ToString());
    private static Resource Database(string serverId) => new("sql:database", "Orders", "SQL", "test", "local", ResourceState.Running,
        [], "1", DateTimeOffset.UtcNow, [], ParentResourceId: serverId,
        TypeId: SqlDatabaseResourceTypeProvider.ResourceTypeId.ToString());

    public sealed class CapturedDatabases : SqlServerDatabases
    {
        [Inject] public ManagerProxy Capture { get; set; } = null!;
        protected override void OnInitialized() { base.OnInitialized(); Capture.Component = this; }
    }

    private static ParameterView Parameters() => ParameterView.FromDictionary(
        new Dictionary<string, object?> { ["ResourceId"] = "sql:server" });

    private static async Task Render(Func<HtmlRenderer, Task> test, Func<Task<Resource?>> lookup, Action<ManagerProxy>? configure = null)
    {
        var manager = DispatchProxy.Create<IResourceManager, ManagerProxy>();
        var proxy = (ManagerProxy)(object)manager;
        proxy.Lookup = lookup;
        configure?.Invoke(proxy);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJsRuntime>();
        services.AddSingleton(manager);
        services.AddSingleton(proxy);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(() => test(renderer));
    }

    public class ManagerProxy : DispatchProxy
    {
        public CapturedDatabases? Component;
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

    private sealed class PrerenderJsRuntime : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException("No JavaScript during prerender.");
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<T>(identifier, args);
    }
}
