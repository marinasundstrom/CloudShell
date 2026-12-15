using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.Client;
using CloudShell.ControlPlane.Hosting;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.SplitHosting.UI;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static CloudShell.Sample.Tests.LiveKeycloakIdentitySetupTests;

namespace CloudShell.Sample.Tests;

[Collection(SampleSmokeCollection.Name)]
public sealed class LiveKeycloakDelegationTests
{
    private const string Subject = "a192310e-809c-4cce-b9f0-ec543fa10ef7";
    private const string Shell = "https://localhost:5011";
    private readonly string password = Guid.NewGuid().ToString("N");
    private readonly string secret = Guid.NewGuid().ToString("N");

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    public async Task KeycloakSignIn_DelegatesOnlyToAuthorizedDestinations()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var ct = timeout.Token;
        var name = "cloudshell-delegation-" + Guid.NewGuid().ToString("N");
        var root = Directory.CreateTempSubdirectory("cloudshell-delegation-");
        try
        {
            var issuer = await StartKeycloakAsync(name, root, ct);
            await using var test = await StartPlaneAsync(root, issuer, "test", ct);
            await using var production = await StartPlaneAsync(root, issuer, "production", ct);
            using var routes = new Destinations(test, production);
            var builder = CreateBuilder(root, "shell");
            var config = builder.Configuration;
            config["Authentication:Mode"] = "OpenIdConnect";
            config["Authentication:OpenIdConnect:Authority"] = issuer;
            config["Authentication:OpenIdConnect:RequireHttpsMetadata"] = "false";
            config["Authentication:OpenIdConnect:ClientId"] = "shell";
            config["Authentication:OpenIdConnect:ClientSecret"] = secret;
            var auth = builder.Services.AddCloudShellAuthentication(config);
            builder.Services.Configure<OpenIdConnectOptions>(auth.ChallengeScheme, options => options.ResponseMode = "query");
            AuthenticationTicket? ticket = null;
            builder.Services.AddScoped(_ => ticket ?? throw new InvalidOperationException("No signed-in session."));
            builder.Services.AddScoped<AuthenticationStateProvider, ServerAuthenticationStateProvider>();
            builder.Services.AddControlPlaneEnvironmentCatalog(options =>
            {
                options.DefaultEnvironmentId = "test";
                foreach (var id in new[] { "test", "production" })
                    options.Environments.Add(new() { Id = id, DisplayName = id, ConnectionProfile = id, BaseAddress = new($"https://{id}.example.org") });
            }).AddControlPlaneEnvironmentConnections().AddKeycloakDelegation(new()
            {
                TenantId = "team",
                // Deliberately stale shell grant. Production must check its own roster.
                Members = [new() { Issuer = issuer, Subject = Subject, EnvironmentIds = ["test", "production"] }]
            });
            builder.Services.AddSingleton<IHttpMessageHandlerFactory>(routes);
            await using var shell = builder.Build();
            shell.UseAuthentication();
            shell.UseAuthorization();
            shell.MapGet("/session", async (HttpContext context) =>
            {
                ticket = (await context.AuthenticateAsync()).Ticket;
                return Results.NoContent();
            });
            await shell.StartAsync(ct);
            await SignInAsync(shell, issuer, ct);
            Assert.NotNull(ticket);
            Assert.Equal(Subject, ticket.Principal.FindFirstValue(ClaimTypes.NameIdentifier));
            await using var scope = shell.Services.CreateAsyncScope();
            var state = scope.ServiceProvider.GetRequiredService<AuthenticationStateProvider>();
            ((IHostEnvironmentAuthenticationStateProvider)state).SetAuthenticationState(
                Task.FromResult(new AuthenticationState(ticket.Principal)));
            var connections = scope.ServiceProvider.GetRequiredService<ControlPlaneEnvironmentConnectionFactory>();
            using var allowed = await connections.ConnectAsync("test", ct);
            using var denied = await connections.ConnectAsync("production", ct);
            Assert.Equal("test", Assert.Single(await allowed.ControlPlane.ListResourceGroupsAsync(ct)).Id);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => denied.ControlPlane.ListResourceGroupsAsync(ct));
            Assert.Equal(HttpStatusCode.Forbidden, routes.LastStatus);

            // Deliver the Test token to Production in the test transport only.
            routes.Misroute = true;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => allowed.ControlPlane.ListResourceGroupsAsync(ct));
            Assert.Equal(HttpStatusCode.Unauthorized, routes.LastStatus);
        }
        finally
        {
            try { await Docker(CancellationToken.None, "rm", "-f", name); }
            finally { root.Delete(recursive: true); }
        }
    }

    private static WebApplicationBuilder CreateBuilder(DirectoryInfo root, string id)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = root.CreateSubdirectory(id).FullName,
            Args = ["--hostBuilder:reloadConfigOnChange=false"]
        });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration["Authentication:Enabled"] = "true";
        return builder;
    }

    private static async Task<WebApplication> StartPlaneAsync(DirectoryInfo root, string issuer, string id, CancellationToken ct)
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
        config["CloudShell:EnvironmentAccess:Members:0:Subject"] = Subject;
        config["CloudShell:EnvironmentAccess:Members:0:EnvironmentIds:0"] = "test";
        config["Persistence:Provider"] = "Sqlite";
        config["Persistence:ConnectionString"] = "Data Source=Data/control-plane.db";
        builder.AddCloudShellControlPlane().DefineResources(resources => resources.AddResourceGroup(id, id, "Team"));
        var app = builder.Build();
        await app.UseCloudShellControlPlaneAsync();
        app.MapCloudShellControlPlane();
        await app.StartAsync(ct);
        return app;
    }

    private sealed class Destinations(WebApplication test, WebApplication production) : HttpMessageHandler, IHttpMessageHandlerFactory
    {
        private readonly HttpMessageInvoker testApi = new(test.GetTestServer().CreateHandler());
        private readonly HttpMessageInvoker productionApi = new(production.GetTestServer().CreateHandler());
        public HttpStatusCode LastStatus { get; private set; }
        public bool Misroute { get; set; }
        public HttpMessageHandler CreateHandler(string name) => this;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var target = request.RequestUri!.Host == "test.example.org" && !Misroute ? testApi : productionApi;
            var response = await target.SendAsync(request, ct);
            LastStatus = response.StatusCode;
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

    private async Task SignInAsync(WebApplication shell, string issuer, CancellationToken ct)
    {
        using var client = shell.GetTestClient();
        client.BaseAddress = new(Shell);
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
                ["username"] = "alice", ["password"] = password
            })
        };
        var localOrigin = new UriBuilder(login) { Scheme = Uri.UriSchemeHttps }.Uri;
        submit.Headers.Add("Cookie", jar.GetCookieHeader(localOrigin));
        using var result = await browser.SendAsync(submit, ct);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        var callback = result.Headers.Location!;
        Assert.True(callback.GetLeftPart(UriPartial.Path) == Shell + "/signin-oidc");
        await Visit(callback.PathAndQuery, HttpStatusCode.Redirect);
        await Visit("/session", HttpStatusCode.NoContent);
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
        object Audience(string id) => new
        {
            name = id, protocol = "openid-connect", protocolMapper = "oidc-audience-mapper",
            config = new Dictionary<string, string> { ["included.client.audience"] = id, ["access.token.claim"] = "true" }
        };
        return new
        {
            realm = "team", enabled = true, sslRequired = "none",
            roles = new { realm = new[] { new { name = "CloudShell.Reader" } } },
            users = new[] { new
            {
                id = Subject, username = "alice", enabled = true, firstName = "Alice", lastName = "Member",
                email = "alice@example.org", emailVerified = true, realmRoles = new[] { "CloudShell.Reader" },
                credentials = new[] { new { type = "password", value = password, temporary = false } }
            } },
            clients = new object[]
            {
                new { clientId = "test", enabled = true, bearerOnly = true },
                new { clientId = "production", enabled = true, bearerOnly = true },
                new
                {
                    clientId = "shell", enabled = true, secret, publicClient = false, standardFlowEnabled = true,
                    directAccessGrantsEnabled = false, redirectUris = new[] { Shell + "/signin-oidc" },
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
}
