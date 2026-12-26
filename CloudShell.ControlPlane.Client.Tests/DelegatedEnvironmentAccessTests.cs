using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Shell;
using System.Net.Http.Json;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Client.Tests;

public sealed class DelegatedEnvironmentAccessTests
{
    private static void AddRoutes(IServiceCollection services) =>
        services.AddEnvironmentRoutedControlPlane(new Dictionary<string, string>
        {
            ["test"] = "https://test.shell.example.org",
            ["prod"] = "https://prod.shell.example.org",
            ["http"] = "https://other.shell.example.org"
        });

    [Fact]
    public async Task SwitchRequiresFreshAdmissionAndApprovalAndEndsOnlyTheOriginalScope()
    {
        using var services = CreateServices(AddRoutes);
        using var scope = services.CreateScope();
        var binding = scope.ServiceProvider.GetRequiredService<ICloudShellEnvironmentBinding>();
        var selector = Assert.IsAssignableFrom<ICloudShellEnvironmentSwitcher>(binding);
        Assert.Empty(await selector.ListChoicesAsync());
        Assert.True(await binding.BindAsync(new("https://test.shell.example.org/resources")));
        var manager = scope.ServiceProvider.GetRequiredService<IResourceManager>();
        var transport = services.GetRequiredService<Transport>();
        Assert.True(Assert.Single(await selector.ListChoicesAsync()).IsCurrent);
        transport.Identity = new("acme", "prod");
        Assert.Equal([new EnvironmentChoice("test", "Test", true), new EnvironmentChoice("prod", "Production", false)],
            await selector.ListChoicesAsync());
        transport.Identity = new("other", "prod");
        Assert.Equal(EnvironmentSwitchResult.Unavailable, await selector.SwitchAsync("prod", _ => throw new Exception()));
        Assert.Equal(EnvironmentSwitchResult.Unavailable, await selector.SwitchAsync("https://other.invalid", _ => throw new Exception()));
        transport.Identity = new("acme", "prod");
        Assert.Equal(EnvironmentSwitchResult.Stayed, await selector.SwitchAsync("prod", _ => Task.FromResult(false)));
        Assert.Null(selector.NextOrigin);
        await manager.ListResourceGroupsAsync();
        var pending = new TaskCompletionSource<bool>();
        var asked = new TaskCompletionSource();

        var first = selector.SwitchAsync("prod", _ => { asked.SetResult(); return pending.Task; });
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(EnvironmentSwitchResult.Stayed, await selector.SwitchAsync("prod", _ => throw new Exception()));
        pending.SetResult(true);
        Assert.Equal(EnvironmentSwitchResult.Departing, await first);
        Assert.Equal(new Uri("https://prod.shell.example.org"), selector.NextOrigin);
        Assert.Null(binding.DisplayName);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => manager.ListResourceGroupsAsync());
        Assert.Empty(await selector.ListChoicesAsync());
    }

    [Fact]
    public async Task DestinationProbesSkipNonMembersAndCannotSurviveLoginChange()
    {
        using var services = CreateServices(AddRoutes);
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var binding = provider.GetRequiredService<ICloudShellEnvironmentBinding>();
        var selector = Assert.IsAssignableFrom<ICloudShellEnvironmentSwitcher>(binding);
        var login = (Login)provider.GetRequiredService<AuthenticationStateProvider>();
        login.Set("bob");
        Assert.True(await binding.BindAsync(new("https://test.shell.example.org")));
        Assert.Single(await selector.ListChoicesAsync());
        Assert.Single(services.GetRequiredService<Transport>().Headers);
        login.Set("alice");
        Assert.Empty(await selector.ListChoicesAsync());
        Assert.Null(selector.NextOrigin);
    }

    private sealed record Adapter(BoundControlPlaneEnvironment Connection);

    [Fact]
    public async Task ProviderAdaptersRequireAdmissionAndEndWithTheirBinding()
    {
        using var services = CreateServices(collection =>
        {
            AddRoutes(collection);
            collection.AddRoutedProviderAdapter(connection => new Adapter(connection));
        });
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        Adapter Resolve() => provider.GetRequiredKeyedService<Adapter>(typeof(ICloudShellEnvironmentBinding));
        Assert.Throws<UnauthorizedAccessException>(Resolve);
        var binding = provider.GetRequiredService<ICloudShellEnvironmentBinding>();
        Assert.True(await binding.BindAsync(new("https://test.shell.example.org/resources")));
        var adapter = Resolve();
        Assert.Same(provider.GetRequiredService<IControlPlane>(), adapter.Connection.ControlPlane);
        Assert.Same(adapter, Resolve());
        Assert.False(adapter.Connection.Ended.IsCancellationRequested);
        ((Login)provider.GetRequiredService<AuthenticationStateProvider>()).Set("bob");
        Assert.True(adapter.Connection.Ended.IsCancellationRequested);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReconnectRequiresOriginalTicketAndFreshDestinationAdmission(bool replaceLogin)
    {
        using var services = CreateServices(collection =>
        {
            AddRoutes(collection);
            collection.AddLogging().AddAuthentication("shell").AddCookie("shell");
            collection.AddDelegatedCookieSessions("shell");
        });
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var store = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get("shell").SessionStore!;
        var login = (Login)provider.GetRequiredService<AuthenticationStateProvider>();
        var user = (await login.GetAuthenticationStateAsync()).User;
        var ticket = new AuthenticationTicket(user, new AuthenticationProperties
            { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) }, "shell");
        var key = await store.StoreAsync(ticket);
        login.Publish((await store.RetrieveAsync(key))!.Principal);
        var handler = provider.GetRequiredService<CircuitHandler>();
        await handler.OnConnectionUpAsync(null!, default);
        var binding = provider.GetRequiredService<ICloudShellEnvironmentBinding>();
        Assert.True(await binding.BindAsync(new("https://test.shell.example.org/resources")));
        var transport = provider.GetRequiredService<Transport>();
        var manager = provider.GetRequiredService<IResourceManager>();

        login.Publish((await store.RetrieveAsync(key))!.Principal);
        await handler.OnConnectionUpAsync(null!, default);
        Assert.Equal("Test", binding.DisplayName);
        await manager.ListResourceGroupsAsync();
        Assert.Equal(3, transport.Headers.Count);

        // A second login by the same subject must never inherit the first circuit.
        if (replaceLogin) key = await store.StoreAsync(ticket);
        else transport.Identity = new("acme", "production");
        login.Publish((await store.RetrieveAsync(key))!.Principal);
        await handler.OnConnectionUpAsync(null!, default);
        Assert.Null(binding.DisplayName);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => manager.ListResourceGroupsAsync());
        Assert.Equal(replaceLogin ? 3 : 4, transport.Headers.Count);
    }

    [Fact]
    public async Task ScopedManagersRequireAdmissionAndCannotFollowAnotherOriginOrUser()
    {
        using var services = CreateServices(AddRoutes);
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var binding = provider.GetRequiredService<ICloudShellEnvironmentBinding>();
        Assert.Throws<UnauthorizedAccessException>(() => provider.GetRequiredService<IResourceManager>());
        Assert.Throws<UnauthorizedAccessException>(() => provider.GetRequiredService<ICloudShellControlPlaneUserSettingsProvider>());
        Assert.True(await binding.BindAsync(new("https://test.shell.example.org/resources?environment=http")));
        Assert.Equal("Test", binding.DisplayName);
        var manager = provider.GetRequiredService<IResourceManager>();
        Assert.Same(manager, provider.GetRequiredService<IControlPlane>());
        Assert.True(await binding.BindAsync(new("https://test.shell.example.org/settings")));
        Assert.False(await binding.BindAsync(new("https://other.shell.example.org/")));
        await manager.ListResourceGroupsAsync();
        ((Login)provider.GetRequiredService<AuthenticationStateProvider>()).Set("bob");
        Assert.Null(binding.DisplayName);
        Assert.False(await binding.BindAsync(new("https://test.shell.example.org/")));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => manager.ListResourceGroupsAsync());
        Assert.Equal(["Bearer alice-test", "Bearer alice-test"], services.GetRequiredService<Transport>().Headers);
    }

    [Theory]
    [InlineData("https://unknown.example.org", "acme", "test", 0)]
    [InlineData("https://test.shell.example.org:8443", "acme", "test", 0)]
    [InlineData("http://test.shell.example.org", "acme", "test", 0)]
    [InlineData("https://test.shell.example.org", "other", "test", 1)]
    [InlineData("https://test.shell.example.org", "acme", "other", 1)]
    public async Task UnknownOrMismatchedRouteHasNoDefault(string url, string tenant, string environment, int calls)
    {
        using var services = CreateServices(AddRoutes);
        using var scope = services.CreateScope();
        var transport = services.GetRequiredService<Transport>();
        transport.Identity = new(tenant, environment);
        var binding = scope.ServiceProvider.GetRequiredService<ICloudShellEnvironmentBinding>();
        Assert.False(await binding.BindAsync(new(url)));
        Assert.Null(binding.DisplayName);
        Assert.Throws<UnauthorizedAccessException>(() => scope.ServiceProvider.GetRequiredService<IControlPlane>());
        Assert.Equal(calls, transport.Headers.Count);
    }

    [Fact]
    public async Task AuthenticationChangeDuringAdmissionNeverPublishesManagers()
    {
        using var services = CreateServices(AddRoutes);
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;
        var binding = provider.GetRequiredService<ICloudShellEnvironmentBinding>();
        var login = (Login)provider.GetRequiredService<AuthenticationStateProvider>();
        services.GetRequiredService<Transport>().Responding = () => login.Set("bob");
        Assert.False(await binding.BindAsync(new("https://test.shell.example.org/resources")));
        Assert.Null(binding.DisplayName);
        Assert.Throws<UnauthorizedAccessException>(() => provider.GetRequiredService<IResourceManager>());
    }

    [Fact]
    public void AmbiguousOriginsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => new EnvironmentRoutes(new Dictionary<string, string>
        {
            ["test"] = "https://shell.example.org",
            ["production"] = "https://SHELL.example.org:443/"
        }));
    }

    [Fact]
    public async Task RemoteControlPlaneValidatesDelegatedIssuerAudienceAndIndividualSubject()
    {
        using var key = RSA.Create(2048);
        using var issuer = new BuiltInAuthorityTokenService(Options.Create(new CloudShellAuthenticationOptions
        {
            BuiltInAuthority = { Issuer = "https://directory.example.org", SigningKeyPem = key.ExportRSAPrivateKeyPem() }
        }));
        await using var app = await RemoteControlPlaneAuthenticationTests.CreateProtectedAppAsync(
            environment: "test", member: "alice", configure: configuration =>
            {
                configuration["CloudShell:EnvironmentAccess:Members:0:Issuer"] = "https://directory.example.org";
                configuration["Authentication:BuiltInAuthority:Enabled"] = "false";
                configuration["Authentication:ServiceBearer:Enabled"] = "true";
                configuration["Authentication:ServiceBearer:Issuer"] = "https://directory.example.org";
                configuration["Authentication:ServiceBearer:Audience"] = "test";
                configuration["Authentication:ServiceBearer:SigningKeyPem"] = key.ExportSubjectPublicKeyInfoPem();
            });
        using var transport = app.GetTestServer().CreateHandler();
        using var services = CreateServices(services =>
        {
            services.AddSingleton<IHttpMessageHandlerFactory>(new HandlerFactory(transport));
            services.AddSingleton(issuer);
        });
        using var scope = services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<ControlPlaneEnvironmentConnectionFactory>();
        var login = (Login)scope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>();
        var tokens = (Tokens)scope.ServiceProvider.GetRequiredService<IDelegatedEnvironmentTokenProvider>();
        using var alice = await factory.ConnectAsync("test");
        Assert.Empty(await alice.ControlPlane.ListResourceGroupsAsync());
        tokens.OverrideAudience = "production";
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => alice.ControlPlane.ListResourceGroupsAsync());
        tokens.OverrideAudience = null;
        login.Set("bob");
        using var bob = await factory.ConnectAsync("test");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bob.ControlPlane.ListResourceGroupsAsync());
    }

    private sealed class HandlerFactory(HttpMessageHandler handler) : IHttpMessageHandlerFactory
    {
        public HttpMessageHandler CreateHandler(string name) => handler;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task OpenLogReadEndsAfterHeadersWhenConnectionOrLoginEnds(bool disposeConnection, bool paused)
    {
        using var services = CreateServices();
        using var scope = services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<ControlPlaneEnvironmentConnectionFactory>();
        using var connection = await factory.ConnectAsync("test");
        var pipe = new System.IO.Pipelines.Pipe();
        services.GetRequiredService<Transport>().LogStream = pipe.Reader.AsStream();
        await using var session = await connection.ControlPlane.OpenLogSessionAsync(new(["live"]));
        Assert.NotNull(session);
        await using var stream = session.StreamAsync().GetAsyncEnumerator();
        await pipe.Writer.WriteAsync("""{"sourceId":"live","entry":{"message":"first"}}"""u8.ToArray());
        await pipe.Writer.WriteAsync("\n"u8.ToArray());
        Assert.True(await stream.MoveNextAsync());
        Assert.Equal("first", stream.Current.Entry.Message);
        var pending = paused ? null : stream.MoveNextAsync().AsTask();
        Assert.False(pending?.IsCompleted ?? false);

        if (disposeConnection) connection.Dispose();
        else ((Login)scope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>()).Set("bob");

        if (paused)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!(await pipe.Writer.WriteAsync("later"u8.ToArray(), timeout.Token)).IsCompleted)
                await Task.Delay(10, timeout.Token);
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            (pending ?? stream.MoveNextAsync().AsTask()).WaitAsync(TimeSpan.FromSeconds(5)));
        await pipe.Writer.CompleteAsync();
    }

    [Fact]
    public async Task ChangingUsersInvalidatesExistingConnectionsEvenWhenBothUsersAreMembers()
    {
        using var services = CreateServices();
        using var scope = services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<ControlPlaneEnvironmentConnectionFactory>();
        var login = (Login)scope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>();
        var transport = services.GetRequiredService<Transport>();
        using var alice = await factory.ConnectAsync("test");
        await alice.ControlPlane.ListResourceGroupsAsync();
        login.Set("bob");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => alice.ControlPlane.ListResourceGroupsAsync());
        using var bob = await factory.ConnectAsync("test");
        await bob.ControlPlane.ListResourceGroupsAsync();
        login.Set(null);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => bob.ControlPlane.ListResourceGroupsAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await factory.ConnectAsync("test"));
        Assert.Equal(["Bearer alice-test", "Bearer bob-test"], transport.Headers);
    }

    [Fact]
    public async Task SignOutWhileAcquiringTokenSendsNothing()
    {
        using var services = CreateServices();
        using var scope = services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<ControlPlaneEnvironmentConnectionFactory>();
        var login = (Login)scope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>();
        var tokens = (Tokens)scope.ServiceProvider.GetRequiredService<IDelegatedEnvironmentTokenProvider>();
        using var connection = await factory.ConnectAsync("test");
        tokens.Acquiring = () => login.Set(null);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => connection.ControlPlane.ListResourceGroupsAsync());
        Assert.Empty(services.GetRequiredService<Transport>().Headers);
    }

    [Fact]
    public async Task MissingTokenAndInsecureDestinationFailClosed()
    {
        using var services = CreateServices();
        using var scope = services.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<ControlPlaneEnvironmentConnectionFactory>();
        var tokens = (Tokens)scope.ServiceProvider.GetRequiredService<IDelegatedEnvironmentTokenProvider>();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await factory.ConnectAsync("http"));
        using var connection = await factory.ConnectAsync("test");
        tokens.Empty = true;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => connection.ControlPlane.ListResourceGroupsAsync());
        Assert.Empty(services.GetRequiredService<Transport>().Headers);
    }

    private static ServiceProvider CreateServices(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection()
            .AddControlPlaneEnvironmentCatalog(options =>
            {
                options.DefaultEnvironmentId = "test";
                options.Environments =
                [
                    new() { Id = "test", DisplayName = "Test", ConnectionProfile = "test", BaseAddress = new("https://test.example.org") },
                    new() { Id = "prod", DisplayName = "Production", ConnectionProfile = "prod", BaseAddress = new("https://prod.example.org") },
                    new() { Id = "http", DisplayName = "HTTP", ConnectionProfile = "http", BaseAddress = new("http://test.example.org") }
                ];
            })
            .AddControlPlaneEnvironmentConnections()
            .AddScoped<AuthenticationStateProvider, Login>()
            .AddDelegatedEnvironmentAccess<Tokens>(new()
            {
                TenantId = "acme",
                Members =
                [
                    new() { Issuer = "https://directory.example.org", Subject = "alice", EnvironmentIds = ["test", "http", "prod"] },
                    new() { Issuer = "https://directory.example.org", Subject = "bob", EnvironmentIds = ["test"] }
                ]
            });
        services.AddSingleton<Transport>();
        services.AddSingleton<IHttpMessageHandlerFactory>(sp => sp.GetRequiredService<Transport>());
        configure?.Invoke(services);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private sealed class Login : AuthenticationStateProvider
    {
        private AuthenticationState state = SignedIn("alice");
        private static AuthenticationState SignedIn(string subject) => new(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", subject, ClaimValueTypes.String, "https://directory.example.org")], "external")));
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(state);
        public void Publish(ClaimsPrincipal caller)
        {
            state = new(caller);
            NotifyAuthenticationStateChanged(Task.FromResult(state));
        }

        public void Set(string? subject)
        {
            state = subject is null ? new(new ClaimsPrincipal()) : SignedIn(subject);
            NotifyAuthenticationStateChanged(Task.FromResult(state));
        }
    }

    private sealed class Tokens(BuiltInAuthorityTokenService? issuer = null) : IDelegatedEnvironmentTokenProvider
    {
        public Action? Acquiring;
        public bool Empty;
        public string? OverrideAudience;
        public ValueTask<string> GetAccessTokenAsync(ClaimsPrincipal caller,
            ControlPlaneEnvironmentConnection destination, CancellationToken cancellationToken)
        {
            Acquiring?.Invoke();
            if (issuer is not null)
                return ValueTask.FromResult(issuer.IssueToken(
                    [caller.FindFirst("sub")!, new Claim(ClaimTypes.Role, "CloudShell.Administrator")],
                    OverrideAudience ?? destination.ConnectionProfile, []).AccessToken);
            return ValueTask.FromResult(Empty ? "" : $"{caller.FindFirst("sub")!.Value}-{destination.ConnectionProfile}");
        }
    }

    private sealed class Transport : HttpMessageHandler, IHttpMessageHandlerFactory
    {
        public Action? Responding;
        public Stream? LogStream;
        public ControlPlaneEnvironmentIdentity Identity { get; set; } = new("acme", "test");
        public List<string> Headers { get; } = [];
        public HttpMessageHandler CreateHandler(string name) => this;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Headers.Add(request.Headers.Authorization!.ToString());
            Responding?.Invoke();
            if (LogStream is not null)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = request.RequestUri!.AbsolutePath.EndsWith("/log-sources", StringComparison.Ordinal)
                        ? new StringContent("""[{"id":"live","name":"Live","provider":"test","sourceName":"live"}]""")
                        : new StreamContent(LogStream)
                });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content =
                request.RequestUri!.AbsolutePath == "/api/control-plane/v1/environment"
                    ? JsonContent.Create(Identity) : new StringContent("[]") });
        }
    }
}
