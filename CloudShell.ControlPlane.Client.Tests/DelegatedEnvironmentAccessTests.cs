using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Client.Tests;

public sealed class DelegatedEnvironmentAccessTests
{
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
                    new() { Issuer = "https://directory.example.org", Subject = "alice", EnvironmentIds = ["test", "http"] },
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
        public List<string> Headers { get; } = [];
        public HttpMessageHandler CreateHandler(string name) => this;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Headers.Add(request.Headers.Authorization!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") });
        }
    }
}
