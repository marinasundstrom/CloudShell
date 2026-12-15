using CloudShell.Abstractions.Authorization;
using System.Security.Claims;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace CloudShell.ControlPlane.Client.Tests;

public sealed class ControlPlaneEnvironmentConnectionFactoryTests
{
    [Fact]
    public async Task MembershipFiltersCatalogAndRechecksCallerBeforeResolvingCredentials()
    {
        using var transport = new RecordingTransport();
        var services = new ServiceCollection()
            .AddControlPlaneEnvironmentCatalog(options =>
            {
                options.DefaultEnvironmentId = "production";
                options.Environments = [Entry("staging"), Entry("production")];
            })
            .AddControlPlaneEnvironmentConnections()
            .AddTenantEnvironmentAccess<CallerResolver>(new()
            {
                TenantId = "acme",
                Members = [new() { Issuer = "directory", Subject = "alice", EnvironmentIds = ["staging"] }]
            });
        services.AddSingleton<IHttpMessageHandlerFactory>(new HandlerFactory(transport));
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();
        var access = scope.ServiceProvider.GetRequiredService<TenantEnvironmentAccess>();
        var factory = scope.ServiceProvider.GetRequiredService<ControlPlaneEnvironmentConnectionFactory>();
        var resolver = Assert.IsType<CallerResolver>(scope.ServiceProvider.GetRequiredService<IEnvironmentCredentialResolver>());
        var staging = Assert.Single(await access.ListAccessibleAsync());
        Assert.Equal("staging", staging.Id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await factory.ConnectAsync("production"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            await access.AuthorizeAsync(staging with { BaseAddress = new Uri("https://other.example.test") }));
        Assert.Equal(0, resolver.Calls);
        Assert.Empty(transport.Requests);

        using var connection = await factory.ConnectAsync("staging");
        await connection.ControlPlane.ListResourceGroupsAsync();
        Assert.Equal("Bearer alice-staging", Assert.Single(transport.Requests).Authorization);
        resolver.Subject = "bob";
        Assert.Empty(await access.ListAccessibleAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await factory.ConnectAsync("staging"));
        Assert.Equal(1, resolver.Calls);
    }

    private sealed class CallerResolver : IEnvironmentCredentialResolver
    {
        public int Calls;
        public string Subject = "alice";
        public ValueTask<ClaimsPrincipal> GetCallerAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sub", Subject, ClaimValueTypes.String, "directory")], "external")));

        public ValueTask<ControlPlaneEnvironmentAuthorization> ResolveAsync(ClaimsPrincipal caller,
            ControlPlaneEnvironmentConnection environment, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult(new ControlPlaneEnvironmentAuthorization(
                new Credential($"{caller.FindFirst("sub")!.Value}-{environment.Id}"), []));
        }
    }

    [Fact]
    public async Task DefaultTransportDoesNotFollowRedirectsOrReplayCookies()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        var redirect = false;
        var followed = 0;
        var cookies = new List<string>();
        app.MapGet("/api/control-plane/v1/resource-groups", (HttpContext context) =>
        {
            cookies.Add(context.Request.Headers.Cookie.ToString());
            if (redirect) return Results.Redirect("/redirect-target");
            context.Response.Cookies.Append("environment-session", "test-value");
            return Results.Json(Array.Empty<object>());
        });
        app.MapGet("/redirect-target", () => { followed++; return Results.Json(Array.Empty<object>()); });
        await app.StartAsync();
        try
        {
            var services = new ServiceCollection().AddControlPlaneEnvironmentCatalog(options =>
                options.Environments.Add(new() { Id = "local", DisplayName = "Local", BaseAddress = new Uri(app.Urls.Single()), ConnectionProfile = "local" }))
                .AddControlPlaneEnvironmentConnections();
            services.AddScoped<IControlPlaneEnvironmentAccess>(_ => new Access());
            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            using var connection = await scope.ServiceProvider.GetRequiredService<ControlPlaneEnvironmentConnectionFactory>().ConnectAsync("local");
            await connection.ControlPlane.ListResourceGroupsAsync();
            await connection.ControlPlane.ListResourceGroupsAsync();
            Assert.All(cookies, cookie => Assert.Empty(cookie));
            redirect = true;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => connection.ControlPlane.ListResourceGroupsAsync());
            Assert.Equal(0, followed);
        }
        finally { await app.StopAsync(); }
    }

    [Fact]
    public async Task ConnectionsKeepAllProjectionsAndCredentialsOnTheirDestination()
    {
        using var transport = new RecordingTransport();
        var access = new Access();
        var factory = Factory(access, transport);
        using var staging = await factory.ConnectAsync("staging");
        using var production = await factory.ConnectAsync("production");
        await Task.WhenAll(
            staging.ControlPlane.ListResourceGroupsAsync(), production.ControlPlane.ListResourceGroupsAsync(),
            staging.TagColors.GetAsync(), production.TagColors.GetAsync(),
            staging.Settings.GetSettingsAsync(), production.Settings.GetSettingsAsync(),
            staging.ContainerHostSettings.GetAsync(), production.ContainerHostSettings.GetAsync());

        Assert.Equal(8, transport.Requests.Count);
        foreach (var request in transport.Requests)
        {
            var environment = request.Uri.Host.Split('.')[0];
            Assert.Equal($"Bearer {environment}-token", request.Authorization);
            Assert.StartsWith("/portal/api/", request.Uri.AbsolutePath);
        }
        Assert.Equal(2, access.Calls);
        staging.Dispose();
        await production.ControlPlane.ListResourceGroupsAsync();
        Assert.False(transport.Disposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => staging.ControlPlane.ListResourceGroupsAsync());
    }

    [Fact]
    public async Task InFlightRequestIsNotRetargetedWhenAnotherConnectionIsCreated()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var transport = new RecordingTransport(async request =>
        {
            if (request.RequestUri!.Host.StartsWith("staging"))
            {
                entered.SetResult();
                await release.Task;
            }
        });
        var factory = Factory(new Access(), transport);
        using var staging = await factory.ConnectAsync("staging");
        var pending = staging.ControlPlane.ListResourceGroupsAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            using var production = await factory.ConnectAsync("production");
            await production.ControlPlane.ListResourceGroupsAsync();
        }
        finally { release.SetResult(); }
        await pending;
        Assert.Contains(transport.Requests, r => r.Uri.Host == "staging.example.test" && r.Authorization == "Bearer staging-token");
        Assert.Contains(transport.Requests, r => r.Uri.Host == "production.example.test" && r.Authorization == "Bearer production-token");
    }

    [Fact]
    public async Task UnknownDeniedAndCancelledConnectionsSendNoRequests()
    {
        using var transport = new RecordingTransport();
        var access = new Access { Deny = true };
        var factory = Factory(access, transport);
        await Assert.ThrowsAsync<ArgumentException>(async () => await factory.ConnectAsync("https://unregistered.test"));
        Assert.Equal(0, access.Calls);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await factory.ConnectAsync("production"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await factory.ConnectAsync("staging", cancellation.Token));
        Assert.Equal(1, access.Calls);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task ScopeSnapshotAndCallerCredentialsAreIndependent()
    {
        using var transport = new RecordingTransport();
        var firstAccess = new Access();
        var secondAccess = new Access { Caller = "second" };
        using var first = await Factory(firstAccess, transport).ConnectAsync("staging");
        using var second = await Factory(secondAccess, transport).ConnectAsync("staging");
        firstAccess.Scopes[0] = "Changed.After.Connect";
        await Task.WhenAll(first.ControlPlane.ListResourceGroupsAsync(), second.ControlPlane.ListResourceGroupsAsync());
        Assert.Equal("ControlPlane.Access", firstAccess.Credential!.ObservedScopes!.Single());
        Assert.Contains(transport.Requests, r => r.Authorization == "Bearer staging-token");
        Assert.Contains(transport.Requests, r => r.Authorization == "Bearer staging-second-token");
    }

    [Fact]
    public void RegistrationHasNoImplicitAccessProvider()
    {
        var services = new ServiceCollection().AddControlPlaneEnvironmentCatalog(_ => { })
            .AddControlPlaneEnvironmentConnections();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<ControlPlaneEnvironmentConnectionFactory>());
    }

    private static ControlPlaneEnvironmentConnectionFactory Factory(Access access, RecordingTransport transport) =>
        new(new ControlPlaneEnvironmentCatalog(new()
        {
            DefaultEnvironmentId = "staging",
            Environments = [Entry("staging"), Entry("production")]
        }), access, new HandlerFactory(transport));

    private static ControlPlaneEnvironmentEntry Entry(string id) => new()
    {
        Id = id, DisplayName = id, BaseAddress = new Uri($"https://{id}.example.test/portal"), ConnectionProfile = id
    };

    private sealed class HandlerFactory(HttpMessageHandler handler) : IHttpMessageHandlerFactory
    {
        public HttpMessageHandler CreateHandler(string name) => handler;
    }

    private sealed class Access : IControlPlaneEnvironmentAccess
    {
        public int Calls;
        public bool Deny;
        public string? Caller;
        public string[] Scopes = ["ControlPlane.Access"];
        public Credential? Credential;
        public ValueTask<ControlPlaneEnvironmentAuthorization> AuthorizeAsync(ControlPlaneEnvironmentConnection environment, CancellationToken cancellationToken)
        {
            Calls++;
            if (Deny) throw new UnauthorizedAccessException();
            Credential = new Credential($"{environment.Id}{(Caller is null ? "" : "-" + Caller)}-token");
            return ValueTask.FromResult(new ControlPlaneEnvironmentAuthorization(Credential, Scopes));
        }
    }

    private sealed class Credential(string token) : ControlPlaneCredential
    {
        public IReadOnlyList<string>? ObservedScopes;
        public override ValueTask<ControlPlaneAuthenticationResult?> AuthenticateAsync(ControlPlaneAuthenticationContext context, CancellationToken cancellationToken = default)
        {
            ObservedScopes = context.Scopes;
            return ValueTask.FromResult<ControlPlaneAuthenticationResult?>(new(new Dictionary<string, string> { ["Authorization"] = "Bearer " + token }));
        }
    }

    private sealed class RecordingTransport(Func<HttpRequestMessage, Task>? beforeResponse = null) : HttpMessageHandler
    {
        public ConcurrentQueue<(Uri Uri, string? Authorization)> Requests { get; } = new();
        public bool Disposed;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (beforeResponse is not null) await beforeResponse(request);
            Requests.Enqueue((request.RequestUri!, request.Headers.Authorization?.ToString()));
            var json = request.RequestUri!.AbsolutePath.EndsWith("tag-colors") || request.RequestUri.AbsolutePath.EndsWith("container-host-settings") ? "{}" : "[]";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }
}
