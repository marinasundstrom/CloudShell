using CloudShell.ControlPlane.Authentication;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Logs;
using CloudShell.EventBroker.Client;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.Shell;
using CloudShell.Hosting;
using CloudShell.Hosting.Components;
using CloudShell.Hosting.ResourceManager;
using CloudShell.ControlPlane.Client;
using CloudShell.ControlPlane.Hosting;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI;
using CloudShell.ResourceModel;
using CloudShell.SplitHosting.UI;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static CloudShell.Sample.Tests.LiveKeycloakIdentitySetupTests;

namespace CloudShell.Sample.Tests;

[Collection(SampleSmokeCollection.Name)]
public sealed partial class LiveKeycloakDelegationTests
{
    private const string Bob = "773647fe-3cc3-4214-9cb8-8c5a8492195a";
    private const string Alice = "a192310e-809c-4cce-b9f0-ec543fa10ef7";
    private const string AppDetails = "/resources/application.container-app%3Aapi/details?tab=application%3A";
    private static int Replicas(string id) => id == "test" ? 2 : 5;
    private int? browserPort = null;
    private LiveContainerRollout? liveRollout = null;
    private string Shell(string id) => browserPort is null
        ? $"https://{id}.shell.example.org" : $"https://{id}.localhost:{browserPort}";
    private readonly string alicePassword = Guid.NewGuid().ToString("N");
    private readonly string bobPassword = Guid.NewGuid().ToString("N");
    private readonly string secret = Guid.NewGuid().ToString("N");

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    public Task KeycloakSignIn_DelegatesOnlyToAuthorizedDestinations() =>
        WithShellAsync(async (shell, issuer, test, production, routes, ct) =>
        {
            var bothSignedIn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var bobStreaming = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var count = 0;
            var principals = new System.Collections.Concurrent.ConcurrentDictionary<string, ClaimsPrincipal>();
            shell.MapGet("/session", (HttpContext context) =>
            {
                var subject = context.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
                Assert.True(subject is Alice or Bob);
                principals[subject] = context.User;
                return Results.Text(subject == Alice ? "test" : "production");
            }).RequireAuthorization();
            shell.MapPost("/sign-out", async (HttpContext context) => await context.SignOutAsync());
            await shell.StartAsync(ct);

            async Task ExerciseCircuitAsync(string subject, string username, string password)
            {
                var (target, other) = subject == Alice ? ("test", "production") : ("production", "test");
                var cookies = await SignInAsync(shell, issuer, username, password, target, ct);
                using var browser = shell.GetTestClient();
                var page = new Uri(Shell(target) + "/resources");
                using var open = new HttpRequestMessage(HttpMethod.Get, page);
                open.Headers.Add("Cookie", cookies.GetCookieHeader(page));
                using var html = await browser.SendAsync(open, ct);
                html.EnsureSuccessStatusCode();
                Assert.Contains("Team " + target, await html.Content.ReadAsStringAsync(ct));

                async Task<string> OpenPaneAsync(string resourceId, string pane)
                {
                    var uri = new Uri(Shell(target) +
                        $"/resources/{Uri.EscapeDataString(resourceId)}/details?tab={Uri.EscapeDataString(pane)}");
                    using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                    request.Headers.Add("Cookie", cookies.GetCookieHeader(uri));
                    using var response = await browser.SendAsync(request, ct);
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadAsStringAsync(ct);
                }

                var deployment = await OpenPaneAsync("application.container-app:api", "application:deployment");
                Assert.Contains($"example/api:{target}", deployment);
                Assert.DoesNotContain($"example/api:{other}", deployment);
                var scaling = await OpenPaneAsync("application.container-app:api", "application:scale-replicas");
                Assert.Contains("graph-container-app-replicas", scaling);
                Assert.Contains($">{Replicas(target)}</dd>", scaling);
                Assert.DoesNotContain($">{Replicas(other)}</dd>", scaling);

                var databases = await OpenPaneAsync("application.sql-server:sql", "application:databases");
                Assert.Contains("SQL Server databases", databases);
                Assert.Contains($"orders_{target}", databases);
                Assert.DoesNotContain($"orders_{other}", databases);

                var streams = await OpenPaneAsync("event.broker:events", "general:streams");
                Assert.Contains($"stream-{target}", streams);
                Assert.DoesNotContain($"stream-{other}", streams);

                // Other runtime-specific services have no delegated adapter in this UI host.
                foreach (var (resourceIdForPane, pane, expected) in new[]
                {
                    ("configuration.store:settings", "general:values", "Setting management unavailable"),
                    ("secrets.vault:vault", "general:secrets", "Secret management unavailable"),
                    ("secrets.vault:vault", "general:certificates", "Certificate management unavailable"),
                    ("iot.device-registry:devices", "general:enrolled-devices", "Device inventory unavailable"),
                    ("application.rabbitmq:queue", "messaging:broker-status", "Broker counters unavailable"),
                    ("application.rabbitmq:queue", "messaging:topology", "Broker topology unavailable")
                })
                {
                    var content = await OpenPaneAsync(resourceIdForPane, pane);
                    Assert.True(content.Contains(expected, StringComparison.Ordinal), $"Expected unavailable state for {pane}.");
                }

                // The HTTP scope has ended. Only the authenticated principal crosses into the circuit.
                await using var circuit = shell.Services.CreateAsyncScope();
                var services = circuit.ServiceProvider;
                Assert.Null(services.GetRequiredService<IHttpContextAccessor>().HttpContext);
                var user = principals[subject];
                var state = services.GetRequiredService<AuthenticationStateProvider>();
                ((IHostEnvironmentAuthenticationStateProvider)state).SetAuthenticationState(
                    Task.FromResult(new AuthenticationState(user)));
                var connections = services.GetRequiredService<ControlPlaneEnvironmentConnectionFactory>();
                using var allowed = await connections.ConnectAsync(target, ct);
                using var denied = await connections.ConnectAsync(other, ct);

                // Keep both user scopes alive while resolving their outbound credentials.
                if (Interlocked.Increment(ref count) == 2)
                    bothSignedIn.SetResult();
                await bothSignedIn.Task.WaitAsync(TimeSpan.FromSeconds(45), ct);
                const string resourceId = "cloudshell.network:orders";
                var binding = services.GetRequiredService<ICloudShellEnvironmentBinding>();
                Assert.True(await binding.BindAsync(page, ct));
                var selector = Assert.IsAssignableFrom<ICloudShellEnvironmentSwitcher>(binding);
                var only = Assert.Single(await selector.ListChoicesAsync(ct));
                Assert.Equal(target, only.Id);
                Assert.True(only.IsCurrent);
                var invalidated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                binding.Invalidated += () => invalidated.TrySetResult();
                var resource = await services.GetRequiredService<IResourceManager>().GetResourceAsync(resourceId, ct);
                Assert.NotNull(resource);
                Assert.Equal(resourceId, resource.Id);
                Assert.Equal(target, resource.EffectiveDisplayName);
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => denied.ControlPlane.GetResourceAsync(resourceId, ct));

                // Exercise audience validation independently of the shell's destination checks.
                var provider = services.GetRequiredService<IDelegatedEnvironmentTokenProvider>();
                var token = await provider.GetAccessTokenAsync(user, allowed.Environment, ct);
                using var wrong = (other == "production" ? production : test).GetTestClient();
                wrong.DefaultRequestHeaders.Authorization = new("Bearer", token);
                using var response = await wrong.GetAsync("/api/control-plane/v1/resource-groups", ct);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

                if (subject == Alice)
                    await VerifyDestinationGrantsAsync(test, allowed, binding, user, services, token, ct);

                // Exercise a separately owned bundle so circuit disposal cannot mask a stale login.
                var source = (subject == Alice ? test : production).Services.GetRequiredService<LiveLogs>();
                await using var logs = await allowed.ControlPlane.OpenLogSessionAsync(new([source.Id]), ct);
                Assert.NotNull(logs);
                await using var stream = logs.StreamAsync(0, ct).GetAsyncEnumerator();
                Assert.True(await stream.MoveNextAsync());
                Assert.Equal(target, stream.Current.Entry.Message);
                var pending = stream.MoveNextAsync().AsTask();
                Assert.False(pending.IsCompleted);
                if (subject == Alice)
                    await bobStreaming.Task.WaitAsync(TimeSpan.FromSeconds(45), ct);
                else
                {
                    bobStreaming.SetResult();
                    Assert.True(await pending.WaitAsync(TimeSpan.FromSeconds(45), ct));
                    Assert.Equal("still authorized", stream.Current.Entry.Message);
                    pending = stream.MoveNextAsync().AsTask();
                }

                var ended = services.GetRequiredService<IDelegatedCookieSessions>().GetSessionEnded(user);
                using var logout = shell.GetTestClient();
                var url = new Uri(Shell(target) + "/sign-out");
                using var request = new HttpRequestMessage(HttpMethod.Post, url);
                request.Headers.Add("Cookie", cookies.GetCookieHeader(url));
                using var result = await logout.SendAsync(request, ct);
                result.EnsureSuccessStatusCode();
                Assert.True(ended.IsCancellationRequested);
                await invalidated.Task.WaitAsync(ct);
                Assert.Null(binding.DisplayName);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.False(ct.IsCancellationRequested);
                await source.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
                if (subject == Alice)
                    production.Services.GetRequiredService<LiveLogs>().Continue.SetResult();
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => allowed.ControlPlane.GetResourceAsync(resourceId, ct));
            }

            await Task.WhenAll(
                ExerciseCircuitAsync(Alice, "alice", alicePassword),
                ExerciseCircuitAsync(Bob, "bob", bobPassword));

            // A real sign-in at the wrong origin must never instantiate the resource layout.
            var deniedCookies = await SignInAsync(shell, issuer, "alice", alicePassword, "test", ct, "production");
            using var browser = shell.GetTestClient();
            var page = new Uri(Shell("production") + AppDetails + "deployment");
            using var deepLink = new HttpRequestMessage(HttpMethod.Get, page);
            deepLink.Headers.Add("Cookie", deniedCookies.GetCookieHeader(page));
            using var denied = await browser.SendAsync(deepLink, ct);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            var markup = await denied.Content.ReadAsStringAsync(ct);
            Assert.Contains("Access denied", markup);
            Assert.DoesNotContain("Team production", markup);
            Assert.DoesNotContain("example/api:", markup);
            Assert.Equal(5, routes.Denials);
            Assert.Equal(3, routes.SettingsDenials);
            using var unknown = await browser.GetAsync("https://unknown.shell.example.org/resources", ct);
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        });

    private static void SetReaderScope(WebApplication plane, string group)
    {
        plane.Configuration["Authentication:RoleResourceGroups:CloudShell.Reader:0"] = group;
        ((IConfigurationRoot)plane.Configuration).Reload();
    }

    private static async Task VerifyDestinationGrantsAsync(WebApplication plane, BoundControlPlaneEnvironment bundle,
        ICloudShellEnvironmentBinding binding, ClaimsPrincipal user, IServiceProvider services, string token, CancellationToken ct)
    {
        const string id = "cloudshell.network:orders";
        var login = services.GetRequiredService<IDelegatedCookieSessions>().GetSessionEnded(user);
        var source = plane.Services.GetRequiredKeyedService<LiveLogs>("scoped");
        var selection = new LogSessionOptions([source.Id]);
        var manager = services.GetRequiredService<IResourceManager>();
        using var api = plane.GetTestClient();
        api.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var path = "/api/control-plane/v1/resources/" + Uri.EscapeDataString(id);
        using var before = await api.GetAsync(path, ct);
        before.EnsureSuccessStatusCode();
        var report = await manager.GetEffectiveAccessAsync(id, ct);
        Assert.NotNull(report);
        Assert.Equal(ResourceAccessLevel.Read, report.AccessLevel);
        Assert.NotNull(report.ResourceGroupId);
        Assert.Contains(report.GroupPermissions, p => p.Permission == CloudShellPermissions.ResourceGroups.Read && p.Allowed);
        var read = report.ResourcePermissions.Single(p => p.Permission == CloudShellPermissions.Resources.Read);
        Assert.Contains(new ResourceGrantSource(ResourceGrantSourceKind.RolePermission, "CloudShell.Reader"), read.Sources);
        Assert.Contains(new ResourceGrantSource(ResourceGrantSourceKind.RoleResourceGroup, "CloudShell.Reader", true), read.Sources);
        Assert.DoesNotContain(report.ResourcePermissions, p => p.Permission == CloudShellPermissions.Resources.Manage && p.Allowed);
        await using var logs = await bundle.ControlPlane.OpenLogSessionAsync(selection, ct);
        Assert.NotNull(logs);
        await using var stream = logs.StreamAsync(0, ct).GetAsyncEnumerator();
        Assert.True(await stream.MoveNextAsync());
        var pending = stream.MoveNextAsync().AsTask();
        Assert.False(pending.IsCompleted);

        SetReaderScope(plane, "another-group");
        Assert.False(await pending.WaitAsync(TimeSpan.FromSeconds(10), ct));
        await source.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        using var denied = await api.GetAsync(path, ct);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Null(await manager.GetResourceAsync(id, ct));
        Assert.Null(await manager.GetEffectiveAccessAsync(id, ct));
        Assert.DoesNotContain(await manager.ListResourcesAsync(cancellationToken: ct), resource => resource.Id == id);
        Assert.Null(await bundle.ControlPlane.OpenLogSessionAsync(selection, ct));
        Assert.NotNull(binding.DisplayName);
        Assert.False(login.IsCancellationRequested);

        SetReaderScope(plane, "*");
        using var restored = await api.GetAsync(path, ct);
        restored.EnsureSuccessStatusCode();
        Assert.NotNull(await manager.GetEffectiveAccessAsync(id, ct));
        Assert.NotNull(await manager.GetResourceAsync(id, ct));
        // Change only destination authority while retaining the same delegated caller.
        const string permission = "Authentication:RolePermissions:CloudShell.Reader:0";
        void SetPermission(string value)
        {
            plane.Configuration[permission] = value;
            ((IConfigurationRoot)plane.Configuration).Reload();
        }
        SetPermission(CloudShellPermissions.Shell.Configure);
        Assert.False(await bundle.TagColors.CanConfigureAsync(ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bundle.ContainerHostSettings.GetAsync(ct));
        SetPermission(CloudShellPermissions.ControlPlane.Read);
        Assert.False((await bundle.ContainerHostSettings.GetAsync(ct)).CanConfigure);
        SetPermission(CloudShellPermissions.ControlPlane.Configure);
        var settings = await bundle.ContainerHostSettings.GetAsync(ct);
        Assert.True(settings.CanConfigure);
        Assert.True(await bundle.TagColors.CanConfigureAsync(ct));
        Assert.False(services.GetRequiredService<ICloudShellAuthorizationService>().HasPermission(CloudShellPermissions.Shell.Configure));
        SetPermission(CloudShellPermissions.Shell.Read);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bundle.ContainerHostSettings.SaveAsync(settings.Saved, ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bundle.TagColors.SetAsync(new("team", "blue"), ct));

        await using var fresh = await bundle.ControlPlane.OpenLogSessionAsync(selection, ct);
        Assert.NotNull(fresh);
        await using var resumed = fresh.StreamAsync(0, ct).GetAsyncEnumerator();
        Assert.True(await resumed.MoveNextAsync());
        Assert.Equal("test", resumed.Current.Entry.Message);
        Assert.False(login.IsCancellationRequested);
    }

    private async Task WithShellAsync(
        Func<WebApplication, string, WebApplication, WebApplication, Destinations, CancellationToken, Task> exercise,
        Action<WebApplicationBuilder>? configureHost = null, bool deployment = false)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(liveRollout is { Staged: true } ? 8 : 5));
        var ct = timeout.Token;
        var name = "cloudshell-delegation-" + Guid.NewGuid().ToString("N");
        var root = Directory.CreateTempSubdirectory("cloudshell-delegation-");
        try
        {
            var issuer = await StartKeycloakAsync(name, root, ct);
            await using var test = await StartPlaneAsync(root, issuer, "test", ct, deployment);
            await using var production = await StartPlaneAsync(root, issuer, "production", ct);
            using var routes = new Destinations(test, production);
            var builder = CreateBuilder(root, "shell", configureHost);
            var config = builder.Configuration;
            config["Authentication:Mode"] = "OpenIdConnect";
            config["Authentication:OpenIdConnect:Authority"] = issuer;
            config["Authentication:OpenIdConnect:RequireHttpsMetadata"] = "false";
            config["Authentication:OpenIdConnect:ClientId"] = "shell";
            config["Authentication:OpenIdConnect:ClientSecret"] = secret;
            config["CloudShell:EnvironmentConnections:DefaultEnvironmentId"] = "test";
            config["CloudShell:EnvironmentAccess:TenantId"] = "team";
            // Both shell grants are stale. Each destination must enforce its own roster.
            foreach (var (index, id, subject) in new[] { (0, "test", Alice), (1, "production", Bob) })
            {
                config[$"CloudShell:EnvironmentRoutes:{id}"] = Shell(id);
                var entry = $"CloudShell:EnvironmentConnections:Environments:{index}:";
                config[entry + "Id"] = id;
                config[entry + "DisplayName"] = "Team " + id;
                config[entry + "ConnectionProfile"] = id;
                config[entry + "BaseAddress"] = $"https://{id}.example.org";
                var member = $"CloudShell:EnvironmentAccess:Members:{index}:";
                config[member + "Issuer"] = issuer;
                config[member + "Subject"] = subject;
                config[member + "EnvironmentIds:0"] = "test";
                config[member + "EnvironmentIds:1"] = "production";
            }
            builder.AddEnvironmentHosting();
            builder.Services.Configure<OpenIdConnectOptions>(EnvironmentHosting.Scheme, options => options.ResponseMode = "query");
            builder.AddCloudShellUi()
                .AddExtension(new ResourceManagerExtension(includeSettings: false))
                .AddExtension(new BuiltInProviderResourceManagerUiExtension());
            // Local services must never be resolved, even when present in the UI process.
            builder.Services.AddScoped<IConfigurationStoreRuntimeSettingManager>(_ => throw new InvalidOperationException());
            builder.Services.AddScoped<ISecretsVaultRuntimeSecretManager>(_ => throw new InvalidOperationException());
            builder.Services.AddScoped<IDeviceRegistryRuntimeDeviceManager>(_ => throw new InvalidOperationException());
            builder.Services.AddScoped<IRabbitMQBrokerDashboardProvider>(_ => throw new InvalidOperationException());
            builder.Services.AddScoped<IRabbitMQBrokerTopologyProvider>(_ => throw new InvalidOperationException());
            builder.Services.AddRoutedProviderAdapter<IEventBrokerStreamReader>(connection => new StreamReaderAdapter(connection));
            builder.Services.AddSingleton<IHttpMessageHandlerFactory>(routes);
            await using var shell = builder.Build();
            shell.UseEnvironmentOrigins();
            await shell.UseCloudShellUiAsync();
            shell.MapCloudShellUi<App>().RequireAuthorization();
            await exercise(shell, issuer, test, production, routes, ct);
        }
        finally
        {
            try { await Docker(CancellationToken.None, "rm", "-f", name); }
            finally { root.Delete(recursive: true); }
        }
    }

    private static WebApplicationBuilder CreateBuilder(DirectoryInfo root, string id, Action<WebApplicationBuilder>? configureHost = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = id == "shell" ? typeof(EnvironmentHosting).Assembly.GetName().Name : null,
            ContentRootPath = root.CreateSubdirectory(id).FullName,
            Args = ["--hostBuilder:reloadConfigOnChange=false"]
        });
        if (configureHost is null) builder.WebHost.UseTestServer();
        else configureHost(builder);
        builder.Logging.ClearProviders();
        builder.Configuration["Authentication:Enabled"] = "true";
        return builder;
    }

    private async Task<WebApplication> StartPlaneAsync(DirectoryInfo root, string issuer, string id, CancellationToken ct, bool deployment = false)
    {
        var builder = CreateBuilder(root, id);
        var config = builder.Configuration;
        config["Authentication:Mode"] = "Secret";
        config["Authentication:Secret"] = Guid.NewGuid().ToString("N");
        config["Authentication:RoleClaimType"] = "roles";
        config["Authentication:RoleResourceGroups:CloudShell.Reader:0"] = "*";
        config["Authentication:ServiceBearer:Enabled"] = "true";
        config["Authentication:ServiceBearer:Authority"] = issuer;
        config["Authentication:ServiceBearer:Issuer"] = issuer;
        config["Authentication:ServiceBearer:Audience"] = id;
        config["Authentication:ServiceBearer:RequireHttpsMetadata"] = "false";
        config["CloudShell:EnvironmentAccess:TenantId"] = "team";
        config["CloudShell:EnvironmentAccess:EnvironmentId"] = id;
        config["CloudShell:EnvironmentAccess:Members:0:Issuer"] = issuer;
        config["CloudShell:EnvironmentAccess:Members:0:Subject"] = id == "test" ? Alice : Bob;
        config["CloudShell:EnvironmentAccess:Members:0:EnvironmentIds:0"] = id;
        if (browserPort is not null && id == "production")
        {
            config[InspectorPermission] = CloudShellPermissions.Resources.InspectAccess;
            builder.Services.AddScoped<IResourceAccessPrincipalResolver>(_ => new TestDirectory(issuer));
            // The browser exercises switching. The two-user HTTP test retains disjoint grants.
            config["CloudShell:EnvironmentAccess:Members:1:Issuer"] = issuer;
            config["CloudShell:EnvironmentAccess:Members:1:Subject"] = Alice;
            config["CloudShell:EnvironmentAccess:Members:1:EnvironmentIds:0"] = id;
        }
        config["Persistence:Provider"] = "Sqlite";
        config["Persistence:ConnectionString"] = "Data Source=Data/control-plane.db";
        builder.AddCloudShellControlPlane().DefineResources(resources =>
        {
            var group = resources.AddResourceGroup("team", "Team", "Team");
            if (deployment) liveRollout?.Declare(resources, "team");
            var host = resources.AddDockerHost("sample").WithResourceGroup(group).WithAutoStart(false);
            resources.AddContainerApplication("api").WithResourceGroup(group).WithAutoStart(false)
                .UseDockerHost(host).WithImage($"example/api:{id}").WithReplicas(Replicas(id));
            var server = resources.AddSqlServer("sql").WithResourceGroup(group).WithAutoStart(false)
                .UseContainerHost(host);
            resources.AddSqlDatabase("orders").WithResourceGroup(group).WithAutoStart(false)
                .BelongsToServer(server).WithDatabaseName($"orders_{id}");
            resources.AddConfigurationStore("settings").WithResourceGroup(group).WithAutoStart(false)
                .WithEndpoint("https://settings.example.invalid");
            resources.AddSecretsVault("vault").WithResourceGroup(group).WithAutoStart(false)
                .WithEndpoint("https://vault.example.invalid");
            resources.AddDeviceRegistry("devices").WithResourceGroup(group).WithAutoStart(false)
                .WithEndpoint("https://devices.example.invalid");
            resources.AddEventBroker("events").WithResourceGroup(group).WithAutoStart(false)
                .WithHttpEndpoint("https://broker.example.invalid");
            resources.AddRabbitMQ("queue").WithResourceGroup(group).WithAutoStart(false);
            resources.AddNetwork("orders").WithDisplayName(id).WithResourceGroup(group)
                .WithNetworkKind("Logical").WithHostReadiness("logicalOnly");
        }).UseNetworkResourceProvider().UseDockerHostResourceProvider().UseContainerApplicationResourceProvider()
            .UseStorageBackedSqlServerResourceProvider().UseSqlDatabaseResourceProvider()
            .UseConfigurationStoreResourceProvider().UseSecretsVaultResourceProvider()
            .UseDeviceRegistryResourceProvider().UseEventBrokerResourceProvider().UseRabbitMQResourceProvider();
        if (deployment && liveRollout is not null) liveRollout.Configure(builder.Services);
        else if (deployment) builder.Services.AddSingleton<IContainerApplicationRuntimeHandler, DeploymentTestRuntime>();
        builder.Services.AddKeyedSingleton("scoped", new LiveLogs(id, "cloudshell.network:orders"));
        builder.Services.AddSingleton<ILogProvider>(sp => sp.GetRequiredKeyedService<LiveLogs>("scoped"));
        builder.Services.AddSingleton(new LiveLogs(id));
        builder.Services.AddSingleton<ILogProvider>(sp => sp.GetRequiredService<LiveLogs>());
        var app = builder.Build();
        await app.UseCloudShellControlPlaneAsync();
        app.MapCloudShellControlPlane();
        await app.StartAsync(ct);
        return app;
    }

    private const string InspectorPermission = "Authentication:RolePermissions:CloudShell.Inspector:0";

    // A trusted destination adapter for the fixture's directory, independent
    // of Alice's live Keycloak login and delegated access token.
    private sealed class TestDirectory(string issuer) : IResourceAccessPrincipalResolver
    {
        public Task<ClaimsPrincipal?> ResolveAsync(string identifier, CancellationToken cancellationToken) =>
            Task.FromResult<ClaimsPrincipal?>(identifier == "bob" ? new ClaimsPrincipal(new ClaimsIdentity([
                new Claim("sub", Bob, ClaimValueTypes.String, issuer),
                new Claim("roles", "CloudShell.Reader")
            ], "directory")) : null);
    }

    private sealed class LiveLogs(string environment, string? resourceId = null) : ILogProvider
    {
        public string Id => resourceId is null ? "delegation.live" : "delegation.scoped";
        public string DisplayName => "Delegation logs";
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<LogSource> GetLogSources() =>
        [
            new(Id, DisplayName, Id, DisplayName, LogSourceKind.Provider, ResourceLogSourceKind.ProviderDefined,
                Capabilities: LogSourceCapabilities.Read | LogSourceCapabilities.Stream,
                ResourceId: resourceId, Origin: ResourceLogSourceOrigin.ProviderProjected, Availability: LogSourceAvailability.Always)
        ];

        public ValueTask<ILogSourceSession?> OpenLogSourceAsync(LogSource source, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ILogSourceSession?>(new DelegateLogSourceSession(Id,
                (_, _, _) => Task.FromResult<IReadOnlyList<LogEntry>>([]), FollowAsync));

        private async IAsyncEnumerable<LogEntry> FollowAsync(int initialEntries,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
        {
            try
            {
                yield return new(DateTimeOffset.UtcNow, environment);
                await Continue.Task.WaitAsync(token);
                yield return new(DateTimeOffset.UtcNow, "still authorized");
                await Task.Delay(Timeout.Infinite, token);
            }
            finally { Stopped.TrySetResult(); }
        }
    }

    private sealed class Destinations(WebApplication test, WebApplication production) : HttpMessageHandler, IHttpMessageHandlerFactory
    {
        private readonly HttpMessageInvoker testApi = new(test.GetTestServer().CreateHandler());
        private readonly HttpMessageInvoker productionApi = new(production.GetTestServer().CreateHandler());
        private int denials;
        private int settingsDenials;
        public int SettingsDenials => Volatile.Read(ref settingsDenials);
        public volatile bool MisrouteTestAdmission = false;
        public volatile bool RejectProductionProbe;
        public int Denials => Volatile.Read(ref denials);
        public HttpMessageHandler CreateHandler(string name) => this;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (RejectProductionProbe && request.RequestUri!.Host == "production.example.org" &&
                request.RequestUri.AbsolutePath == "/api/control-plane/v1/environment")
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            var target = request.RequestUri!.Host switch
            {
                "test.example.org" when MisrouteTestAdmission &&
                    request.RequestUri.AbsolutePath == "/api/control-plane/v1/environment" => productionApi,
                "test.example.org" => testApi,
                "production.example.org" => productionApi,
                _ => throw new InvalidOperationException("Unknown test destination.")
            };
            var response = await target.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                if (request.RequestUri.AbsolutePath is "/api/control-plane/v1/container-host-settings" or "/api/control-plane/v1/tag-colors")
                    Interlocked.Increment(ref settingsDenials);
                else
                    Interlocked.Increment(ref denials);
            }
            return response;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                testApi.Dispose();
                productionApi.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private async Task<CookieContainer> SignInAsync(WebApplication shell, string issuer, string username, string password,
        string expectedTarget, CancellationToken ct, string? origin = null)
    {
        using var client = shell.GetTestClient();
        client.BaseAddress = new(Shell(origin ?? expectedTarget));
        var cookies = new CookieContainer();
        async Task<Uri?> Visit(string path, HttpStatusCode status)
        {
            var url = new Uri(client.BaseAddress, path);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (cookies.GetCookieHeader(url) is { Length: > 0 } headerValue)
                request.Headers.Add("Cookie", headerValue);
            using var response = await client.SendAsync(request, ct);
            Assert.Equal(status, response.StatusCode);
            if (response.Headers.TryGetValues("Set-Cookie", out var headers))
                foreach (var header in headers)
                    cookies.SetCookies(url, header);
            if (status == HttpStatusCode.OK)
                Assert.Equal(expectedTarget, await response.Content.ReadAsStringAsync(ct));
            return response.Headers.Location;
        }

        var challenge = await Visit("/session", HttpStatusCode.Redirect);
        Assert.Equal(issuer + "/protocol/openid-connect/auth", challenge!.GetLeftPart(UriPartial.Path));
        var jar = new CookieContainer();
        using var browser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = jar });
        var html = await browser.GetStringAsync(challenge, ct);
        var action = Regex.Match(html, "<form[^>]+action=\"([^\"]+)\"", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
        Assert.True(action.Success, "Keycloak did not render its sign-in form.");
        var login = new Uri(WebUtility.HtmlDecode(action.Groups[1].Value));
        Assert.StartsWith(issuer + "/", login.GetLeftPart(UriPartial.Path), StringComparison.Ordinal);
        // Keycloak sets Secure cookies for loopback. Model a browser's trusted localhost
        // origin only for this exact form action, with automatic redirects disabled.
        Assert.True(login.IsLoopback);
        using var submit = new HttpRequestMessage(HttpMethod.Post, login)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = username, ["password"] = password
            })
        };
        var localOrigin = new UriBuilder(login) { Scheme = Uri.UriSchemeHttps }.Uri;
        submit.Headers.Add("Cookie", jar.GetCookieHeader(localOrigin));
        using var result = await browser.SendAsync(submit, ct);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        var callback = result.Headers.Location!;
        Assert.True(callback.GetLeftPart(UriPartial.Path) == Shell(origin ?? expectedTarget) + "/signin-oidc");
        await Visit(callback.PathAndQuery, HttpStatusCode.Redirect);
        await Visit("/session", HttpStatusCode.OK);
        return cookies;
    }

    private async Task<string> StartKeycloakAsync(string name, DirectoryInfo root, CancellationToken ct)
    {
        var file = Path.Combine(root.FullName, "team-realm.json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(Realm()), ct);
        await Docker(ct, "run", "-d", "--name", name, "-p", "127.0.0.1::8080",
            "--mount", $"type=bind,source={file},target=/opt/keycloak/data/import/team-realm.json,readonly",
            "quay.io/keycloak/keycloak:26.2", "start-dev", "--import-realm");
        var port = (await Docker(ct, "port", name, "8080/tcp")).Trim().Split(':')[^1];
        var issuer = $"http://127.0.0.1:{port}/realms/team";
        using var client = new HttpClient();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var ready = await client.GetAsync(issuer + "/.well-known/openid-configuration", ct);
                if (ready.IsSuccessStatusCode) return issuer;
            }
            catch (HttpRequestException) { }
            await Task.Delay(500, ct);
        }
    }

    private object Realm()
    {
        static object User(string id, string username, string password) => new
        {
            id, username, enabled = true, firstName = username, lastName = "Member",
            email = $"{username}@example.org", emailVerified = true, realmRoles = id == Alice ? new[] { "CloudShell.Reader", "CloudShell.Inspector" } : new[] { "CloudShell.Reader" },
            credentials = new[] { new { type = "password", value = password, temporary = false } }
        };
        static object Audience(string id) => new
        {
            name = id, protocol = "openid-connect", protocolMapper = "oidc-audience-mapper",
            config = new Dictionary<string, string> { ["included.client.audience"] = id, ["access.token.claim"] = "true" }
        };
        return new
        {
            realm = "team", enabled = true, sslRequired = "none",
            roles = new { realm = new[] { new { name = "CloudShell.Reader" }, new { name = "CloudShell.Inspector" } } },
            users = new[] { User(Alice, "alice", alicePassword), User(Bob, "bob", bobPassword) },
            clients = new object[]
            {
                new { clientId = "test", enabled = true, bearerOnly = true },
                new { clientId = "production", enabled = true, bearerOnly = true },
                new
                {
                    clientId = "shell", enabled = true, secret, publicClient = false, standardFlowEnabled = true,
                    directAccessGrantsEnabled = false, redirectUris = new[] { Shell("test") + "/signin-oidc", Shell("production") + "/signin-oidc" },
                    attributes = new Dictionary<string, string> { ["standard.token.exchange.enabled"] = "true" },
                    protocolMappers = new object[]
                    {
                        Audience("test"), Audience("production"),
                        new
                        {
                            name = "roles", protocol = "openid-connect", protocolMapper = "oidc-usermodel-realm-role-mapper",
                            config = new Dictionary<string, string>
                            {
                                ["claim.name"] = "roles", ["access.token.claim"] = "true", ["multivalued"] = "true",
                                ["jsonType.label"] = "String"
                            }
                        }
                    }
                }
            }
        };
    }

    private sealed class StreamReaderAdapter(BoundControlPlaneEnvironment connection) : IEventBrokerStreamReader
    {
        public async Task<IReadOnlyList<EventBrokerStreamSummary>> ListStreamsAsync(
            string brokerId, CancellationToken cancellationToken = default)
        {
            Assert.Equal("event.broker:events", brokerId);
            var marker = await connection.ControlPlane.GetResourceAsync("cloudshell.network:orders", cancellationToken);
            return [new($"stream-{marker!.EffectiveDisplayName}", 4, 4, DateTimeOffset.UtcNow)];
        }
    }
}
