using CloudShell.Client.Authentication;
using CloudShell.Abstractions.Authentication;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.Hosting;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ControlPlane.ResourceManager;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace CloudShell.ControlPlane.Client.Tests;

public sealed partial class RemoteControlPlaneAuthenticationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CliApprovalRequiresCookieAndAntiforgeryAndCanOnlyBeRedeemedOnce(bool approve)
    {
        await using var app = await CreateIdentityProtectedAppAsync(useInMemoryIdentity: true, cliLogin: true);
        const string userName = "developer@example.test";
        await CreateIdentityUserAsync(app, userName, "CloudShell123!");
        using var cli = app.GetTestClient();
        const string api = "/api/auth/v1/cli";
        var login = (await cli.GetFromJsonAsync<CloudShellLogin>(api))!;
        var start = await cli.PostAsync(api + "/device", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["client_id"] = login.ClientId, ["scope"] = login.Scope }));
        var grant = await start.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var fields = new Dictionary<string, string>
        {
            ["code"] = grant.GetProperty("user_code").GetString()!,
            ["decision"] = approve ? "approve" : "deny"
        };
        using var browser = app.GetTestClient();
        const string url = api + "/approve";
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync(url)).StatusCode);
        await using var scope = app.Services.CreateAsyncScope();
        var signIn = scope.ServiceProvider.GetRequiredService<SignInManager<IdentityUser>>();
        var user = (await signIn.UserManager.FindByNameAsync(userName))!;
        var principal = await signIn.CreateUserPrincipalAsync(user);
        var cookie = scope.ServiceProvider.GetRequiredService<IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme);
        var ticket = cookie.TicketDataFormat.Protect(new AuthenticationTicket(principal, IdentityConstants.ApplicationScheme));
        browser.DefaultRequestHeaders.Add("Cookie", $"{cookie.Cookie.Name}={ticket}");
        var page = await browser.GetAsync(url);
        page.EnsureSuccessStatusCode();
        var html = await page.Content.ReadAsStringAsync();
        Assert.DoesNotContain(grant.GetProperty("device_code").GetString()!, html);
        browser.DefaultRequestHeaders.Add("Cookie", page.Headers.GetValues("Set-Cookie").First().Split(';')[0]);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync(url, new FormUrlEncodedContent(fields))).StatusCode);
        fields["__RequestVerificationToken"] = html.Split("name=\"__RequestVerificationToken\" value=\"")[1].Split('"')[0];
        (await browser.PostAsync(url, new FormUrlEncodedContent(fields))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync(url, new FormUrlEncodedContent(fields))).StatusCode);
        Task<HttpResponseMessage> Redeem() => cli.PostAsync(api + "/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = login.ClientId, ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            ["device_code"] = grant.GetProperty("device_code").GetString()!
        }));
        var response = await Redeem();
        Assert.Equal(HttpStatusCode.BadRequest, (await Redeem()).StatusCode);
        if (!approve)
        {
            Assert.Contains("access_denied", await response.Content.ReadAsStringAsync());
            return;
        }
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var client = new CloudShellInstallationClient(cli.BaseAddress!,
            new StaticBearerControlPlaneCredential(result.GetProperty("access_token").GetString()!), app.GetTestServer().CreateHandler());
        using var connection = await client.ConnectAsync("test");
        var caller = (await connection.GetCallerAsync())!;
        Assert.Equal(userName, caller.DisplayName);
        Assert.Equal(connection.Context!.Identity, caller.Identity);
    }

    [Fact]
    public async Task InstallationFiltersMembershipAndRejectsMismatchedOperationContexts()
    {
        await using var app = await CreateProtectedAppAsync(environment: "test", configure: config =>
        {
            config["CloudShell:Installation:Id"] = "work";
            config["CloudShell:Installation:Environments:test"] = "teams/test";
            config["CloudShell:Installation:Environments:prod"] = "private-prod";
        });
        using var http = app.GetTestClient();
        const string api = "/api/control-plane/v1/";
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(api + "installation")).StatusCode);
        http.DefaultRequestHeaders.Authorization = new("Bearer", await GetTokenAsync(http));
        using var response = await http.GetAsync(api + "installation");
        Assert.True(response.Headers.CacheControl?.NoStore);
        var installation = (await response.Content.ReadFromJsonAsync<CloudShellInstallation>())!;
        Assert.Equal("work", installation.InstallationId);
        Assert.Equal("acme", installation.TenantId);
        Assert.Equal(new CloudShellEnvironmentRoute("test", "teams/test"), Assert.Single(installation.Environments));
        Assert.DoesNotContain("cloudshell-test", await response.Content.ReadAsStringAsync());
        var identity = (await http.GetFromJsonAsync<CloudShellConnectionIdentity>(api + "connection"))!;
        Assert.Equal(new("work", "acme", "test", installation.Actor), identity);
        http.DefaultRequestHeaders.Add(CloudShellConnectionIdentity.Header, (identity with { EnvironmentId = "prod" }).ToHeaderValue());
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(api + "resources")).StatusCode);
        http.DefaultRequestHeaders.Remove(CloudShellConnectionIdentity.Header);
        http.DefaultRequestHeaders.Add(CloudShellConnectionIdentity.Header, identity.ToHeaderValue());
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(api + "resources")).StatusCode);
    }

    [Fact]
    public async Task NamedStandaloneInstallationRequiresAuthenticationAndHasNoTenant()
    {
        await using var app = await CreateProtectedAppAsync(configure: config =>
        {
            config["CloudShell:Installation:Id"] = "lab";
            config["CloudShell:EnvironmentId"] = "local";
        });
        using var http = app.GetTestClient();
        const string url = "/api/control-plane/v1/installation";
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(url)).StatusCode);
        http.DefaultRequestHeaders.Authorization = new("Bearer", await GetTokenAsync(http));
        var installation = (await http.GetFromJsonAsync<CloudShellInstallation>(url))!;
        Assert.Null(installation.TenantId);
        Assert.Equal(new CloudShellEnvironmentRoute("local", ""), Assert.Single(installation.Environments));
    }

    [Fact]
    public async Task InstallationDoesNotRequireMembershipInDirectoryHostEnvironment()
    {
        await using var app = await CreateProtectedAppAsync(environment: "prod", configure: config =>
        {
            config["CloudShell:Installation:Id"] = "work";
            config["CloudShell:Installation:Environments:test"] = "test";
        });
        using var http = app.GetTestClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", await GetTokenAsync(http));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/control-plane/v1/installation")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/control-plane/v1/connection")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/control-plane/v1/resources")).StatusCode);
    }

    [Fact]
    public async Task DestinationDeniesStaleShellGrantForSameResourceInTwoEnvironments()
    {
        await using var test = await CreateProtectedAppAsync(includeLifecycleResource: true, environment: "test");
        await using var production = await CreateProtectedAppAsync(includeLifecycleResource: true, environment: "production");
        using var routes = new TestDestinations(test, production);
        var catalog = new ControlPlaneEnvironmentCatalog(new()
        {
            DefaultEnvironmentId = "test",
            Environments = [new() { Id = "test", DisplayName = "Test", BaseAddress = new("https://test.example.org"), ConnectionProfile = "test" },
                new() { Id = "production", DisplayName = "Production", BaseAddress = new("https://production.example.org"), ConnectionProfile = "production" }]
        });
        // The shell still lists Production. Its Control Plane only grants access to Test.
        var membership = new TenantMembership(new()
        {
            TenantId = "acme",
            Members = [new() { Issuer = "http://localhost", Subject = "cloudshell-test", EnvironmentIds = ["test", "production"] }]
        });
        var access = new TenantEnvironmentAccess(catalog, membership, routes);
        var factory = new ControlPlaneEnvironmentConnectionFactory(catalog, access, routes);
        using var allowed = await factory.ConnectAsync("test");
        using var denied = await factory.ConnectAsync("production");
        const string id = ContractLifecycleResourceProvider.ResourceId;
        var read = allowed.ControlPlane.GetResourceAsync(id);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => denied.ControlPlane.GetResourceAsync(id));
        Assert.Equal(id, (await read)!.Id);
    }

    private sealed class TestDestinations(WebApplication test, WebApplication production)
        : HttpMessageHandler, IHttpMessageHandlerFactory, IEnvironmentCredentialResolver
    {
        private readonly HttpMessageInvoker testApi = new(test.GetTestServer().CreateHandler());
        private readonly HttpMessageInvoker productionApi = new(production.GetTestServer().CreateHandler());

        public HttpMessageHandler CreateHandler(string name) => this;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            (request.RequestUri!.Host switch
            {
                "test.example.org" => testApi,
                "production.example.org" => productionApi,
                _ => throw new InvalidOperationException()
            }).SendAsync(request, cancellationToken);

        public ValueTask<ClaimsPrincipal> GetCallerAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sub", "cloudshell-test", ClaimValueTypes.String, "http://localhost")], "test")));

        public async ValueTask<ControlPlaneEnvironmentAuthorization> ResolveAsync(ClaimsPrincipal caller,
            ControlPlaneEnvironmentConnection environment, CancellationToken cancellationToken)
        {
            using var client = (environment.Id == "test" ? test : production).GetTestClient();
            var token = await GetTokenAsync(client, caller.FindFirst("sub")!.Value);
            return new(new StaticBearerControlPlaneCredential(token), ["ControlPlane.Access"]);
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

    [Theory]
    [InlineData("test", "cloudshell-test", HttpStatusCode.OK)]
    [InlineData("production", "cloudshell-test", HttpStatusCode.Forbidden)]
    [InlineData("test", "revoked", HttpStatusCode.Forbidden)]
    public async Task DestinationChecksAdmissionBeforeResourcePermissions(
        string environment, string member, HttpStatusCode expected)
    {
        await using var app = await CreateProtectedAppAsync(environment: environment, member: member);
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", await GetTokenAsync(client));
        using var response = await client.GetAsync("/api/control-plane/v1/resource-groups");
        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.Forbidden)
        {
            Assert.Empty(await response.Content.ReadAsStringAsync());
            using var deployment = await client.PostAsJsonAsync("/api/container-apps/v1/orders/deployments", new { });
            Assert.Equal(HttpStatusCode.Forbidden, deployment.StatusCode);
        }
    }

    [Fact]
    public async Task WrongAudienceDoesNotAuthorizeTenantMember()
    {
        await using var app = await CreateProtectedAppAsync(environment: "test");
        using var client = app.GetTestClient();
        var authority = app.Services.GetRequiredService<BuiltInAuthorityTokenService>();
        var token = authority.IssueToken([new Claim(ClaimTypes.NameIdentifier, "cloudshell-test")],
            "other-control-plane", []);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);
        using var response = await client.GetAsync("/api/control-plane/v1/resource-groups");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("directory-a", HttpStatusCode.OK)]
    [InlineData("directory-b", HttpStatusCode.Forbidden)]
    public async Task ExternalDirectoryExtensionUsesIssuerAndStableSubject(string configuredIssuer, HttpStatusCode expected)
    {
        await using var app = await CreateProtectedAppAsync(environment: "test",
            member: DirectoryHandler.ObjectId, externalIssuer: configuredIssuer);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync("/api/control-plane/v1/resource-groups");
        Assert.Equal(expected, response.StatusCode);
    }

    // Stand-in for a trusted host extension after directory authentication.
    private sealed class DirectoryHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string ObjectId = "613f34bc-e848-4a60-a0cc-c8712948e767";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, ObjectId, ClaimValueTypes.String, "directory-a"),
                new Claim(ClaimTypes.Role, "CloudShell.Administrator")
            ], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    [Fact]
    public async Task StaticBearerCredential_CanCallProtectedControlPlane()
    {
        await using var app = await CreateProtectedAppAsync();
        var token = await GetTokenAsync(app.GetTestClient());
        var controlPlane = CreateClient(
            app,
            new StaticBearerControlPlaneCredential(token),
            CreateOptions());

        var groups = await controlPlane.ListResourceGroupsAsync();

        Assert.Empty(groups);
    }

    [Fact]
    public async Task ClientCredentialsCredential_CanCallProtectedControlPlane()
    {
        await using var app = await CreateProtectedAppAsync();
        var options = CreateOptions(credential =>
        {
            credential.Mode = "ClientCredentials";
            credential.ClientId = "cloudshell-test";
            credential.ClientSecret = "local-development-client-secret";
            credential.Scopes = ["ControlPlane.Access"];
        });
        var credential = new ClientCredentialsControlPlaneCredential(
            new TestServerHttpClientFactory(app),
            Options.Create(options));
        var controlPlane = CreateClient(app, credential, options);

        var groups = await controlPlane.ListResourceGroupsAsync();

        Assert.Empty(groups);
    }

    [Fact]
    public async Task CloudShellResourceCredential_CanCallProtectedControlPlane()
    {
        await using var app = await CreateProtectedAppAsync();
        var token = await GetTokenAsync(app.GetTestClient());
        var resourceCredential = new TestCloudShellResourceCredential(token);
        var controlPlane = CreateClient(
            app,
            new CloudShellResourceControlPlaneCredential(resourceCredential),
            CreateOptions());

        var groups = await controlPlane.ListResourceGroupsAsync();

        Assert.Empty(groups);
        Assert.Equal(["ControlPlane.Access"], resourceCredential.RequestedScopes);
    }

    [Fact]
    public async Task CloudShellResourceCredential_UsesConfiguredControlPlaneScopes()
    {
        await using var app = await CreateProtectedAppAsync();
        var token = await GetTokenAsync(app.GetTestClient());
        var resourceCredential = new TestCloudShellResourceCredential(token);
        var options = CreateOptions(credential =>
        {
            credential.Scopes = ["ControlPlane.Access", "Custom.Scope"];
        });
        var controlPlane = CreateClient(
            app,
            new CloudShellResourceControlPlaneCredential(resourceCredential),
            options);

        await controlPlane.ListResourceGroupsAsync();

        Assert.Equal(["ControlPlane.Access", "Custom.Scope"], resourceCredential.RequestedScopes);
    }

    [Fact]
    public async Task ResourcePermissionCredential_CanExecuteScopedResourceAction()
    {
        await using var app = await CreateProtectedAppAsync(includeLifecycleResource: true);
        var token = await GetTokenAsync(
            app.GetTestClient(),
            "cloudshell-lifecycle",
            "local-development-lifecycle-secret");
        var controlPlane = CreateClient(
            app,
            new StaticBearerControlPlaneCredential(token),
            CreateOptions());

        var capabilities = await controlPlane.GetResourceOperationCapabilitiesAsync(
            [ContractLifecycleResourceProvider.ResourceId]);
        var result = await controlPlane.ExecuteResourceActionAsync(
            ContractLifecycleResourceProvider.ResourceId,
            ResourceActionIds.Stop);

        var capability = Assert.Single(capabilities).Value;
        Assert.False(capability.CanManage);
        Assert.False(capability.CanDelete);
        Assert.True(capability.CanExecuteAction(ResourceActionIds.Stop));
        Assert.Equal("Executed stop.", result.Message);
        var signal = Assert.Single(result.Signals);
        Assert.Equal(ResourceSignalSeverity.Warning, signal.Severity);
        Assert.Equal("Contract warning.", signal.Message);
        var provider = app.Services.GetRequiredService<ContractLifecycleResourceProvider>();
        Assert.Equal([ResourceActionIds.Stop], provider.ExecutedActions);
    }

    [Fact]
    public async Task ResourcePermissionCredential_CanInspectManagedResourceWithoutReadClaim()
    {
        await using var app = await CreateProtectedAppAsync(includeLifecycleResource: true);
        var token = await GetTokenAsync(
            app.GetTestClient(),
            "cloudshell-resource-manager",
            "local-development-resource-manager-secret");
        var controlPlane = CreateClient(
            app,
            new StaticBearerControlPlaneCredential(token),
            CreateOptions());

        var resource = await controlPlane.GetResourceAsync(ContractLifecycleResourceProvider.ResourceId);
        var capabilities = await controlPlane.GetResourceOperationCapabilitiesAsync(
            [ContractLifecycleResourceProvider.ResourceId]);

        Assert.NotNull(resource);
        Assert.Equal(ContractLifecycleResourceProvider.ResourceId, resource.Id);
        var capability = Assert.Single(capabilities).Value;
        Assert.True(capability.CanManage);
        Assert.True(capability.CanDelete);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScopedInspectionUsesDestinationIdentityAndDoesNotImpersonate(bool memory)
    {
        await using var app = await CreateIdentityProtectedAppAsync(includeLifecycleResource: true, useInMemoryIdentity: memory);
        const string id = ContractLifecycleResourceProvider.ResourceId;
        const string inspector = "inspector@example.test";
        const string user = "operator@example.test";
        const string password = "CloudShell123!";
        Claim Grant(string permission) => new(CloudShellAuthorizationClaimTypes.ResourcePermission,
            ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue(id, permission));
        await CreateIdentityUserAsync(app, inspector, password, Grant(CloudShellPermissions.Resources.Read),
            Grant(CloudShellPermissions.Resources.InspectAccess));
        await CreateIdentityUserAsync(app, user, password, Grant(CloudShellPermissions.Resources.Manage));
        using var client = app.GetTestClient();
        var token = await GetPasswordTokenAsync(client, inspector, password);
        var manager = CreateClient(app, new StaticBearerControlPlaneCredential(token), CreateOptions());
        Assert.True((await manager.GetEffectiveAccessAsync(id))!.CanInspectPrincipals);
        var snapshot = await manager.InspectResourceAccessAsync(id, user);
        Assert.NotNull(snapshot);
        Assert.True(snapshot.IsDirectorySnapshot);
        Assert.False(snapshot.CanInspectPrincipals);
        Assert.Equal(ResourceAccessLevel.Manage, snapshot.AccessLevel);
        Assert.Equal(ResourceAccessLevel.Read, (await manager.GetEffectiveAccessAsync(id))!.AccessLevel);

        const string path = "/api/control-plane/v1/resources/contract%3Alifecycle/effective-access/inspect";
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        using var found = await client.PostAsJsonAsync(path, new { identifier = user });
        found.EnsureSuccessStatusCode();
        Assert.True(found.Headers.CacheControl?.Private);
        Assert.True(found.Headers.CacheControl?.NoStore);
        Assert.DoesNotContain(user, await found.Content.ReadAsStringAsync());
        using var absent = await client.PostAsJsonAsync(path, new { identifier = "missing" });
        Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
        var otherToken = await GetPasswordTokenAsync(app.GetTestClient(), user, password);
        client.DefaultRequestHeaders.Authorization = new("Bearer", otherToken);
        using var denied = await client.PostAsJsonAsync(path, new { identifier = inspector, roles = new[] { "CloudShell.Administrator" } });
        Assert.Equal(absent.StatusCode, denied.StatusCode);
        Assert.True(denied.Headers.CacheControl?.NoStore);
        Assert.Equal(await absent.Content.ReadAsStringAsync(), await denied.Content.ReadAsStringAsync());
        Assert.Null(await CreateClient(app, new StaticBearerControlPlaneCredential(otherToken), CreateOptions())
            .InspectResourceAccessAsync(id, inspector));

        var lines = File.ReadAllLines(Path.Combine(app.Environment.ContentRootPath, "Data", "access-audit.jsonl"));
        var entries = lines.Select(line => System.Text.Json.JsonSerializer.Deserialize<AccessAuditEntry>(line)!).ToArray();
        Assert.Equal(["succeeded", "succeeded", "denied", "denied", "denied"], entries.Select(e => e.Outcome));
        Assert.All(entries, e => Assert.Equal("inspect", e.Operation));
        Assert.Equal(entries[0].Actor, entries[2].Actor);
        Assert.NotEqual(entries[0].Actor, entries[3].Actor);
        Assert.NotNull(entries[0].SubjectReference);
        Assert.All(entries.Skip(2), e => Assert.Null(e.SubjectReference));
        foreach (var value in new[] { user, inspector, "missing", token, otherToken })
            Assert.DoesNotContain(lines, line => line.Contains(value));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RemoteOperatorAccessChangesAreScopedAndLiveOnExistingTokens(bool memory)
    {
        await using var app = await CreateIdentityProtectedAppAsync(includeLifecycleResource: true, useInMemoryIdentity: memory);
        const string id = ContractLifecycleResourceProvider.ResourceId;
        const string admin = "admin@example.test";
        const string user = "operator@example.test";
        const string inspector = "inspector@example.test";
        const string password = "CloudShell123!";
        Claim Grant(string permission, string resource = id) => new(CloudShellAuthorizationClaimTypes.ResourcePermission,
            ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue(resource, permission));
        await CreateIdentityUserAsync(app, admin, password, Grant(CloudShellPermissions.Resources.Manage),
            Grant(CloudShellPermissions.Resources.InspectAccess), Grant(CloudShellPermissions.Resources.ManageAccess));
        await CreateIdentityUserAsync(app, inspector, password, Grant(CloudShellPermissions.Resources.Manage),
            Grant(CloudShellPermissions.Resources.InspectAccess), Grant(CloudShellPermissions.Resources.ManageAccess, "other"));
        await CreateIdentityUserAsync(app, user, password, Grant(CloudShellPermissions.Resources.Read));
        using var client = app.GetTestClient();
        var token = await GetPasswordTokenAsync(client, admin, password);
        var manager = CreateClient(app, new StaticBearerControlPlaneCredential(token), CreateOptions());
        var limited = CreateClient(app, new StaticBearerControlPlaneCredential(
            await GetPasswordTokenAsync(client, inspector, password)), CreateOptions());
        var reader = CreateClient(app, new StaticBearerControlPlaneCredential(
            await GetPasswordTokenAsync(client, user, password)), CreateOptions());
        Assert.True((await manager.GetAdministrationAsync()) is { CanReviewOperators: true, CanReadSettings: false });
        Assert.Null(await limited.GetAdministrationAsync());
        Assert.Null(await reader.GetAdministrationAsync());
        Assert.False((await limited.GetEffectiveAccessAsync(id))!.CanManageOperators);
        Assert.Null(await limited.SetOperatorAccessAsync(id, user, true));
        Assert.Null(await manager.SetOperatorAccessAsync(id, admin, true));
        Assert.Null(await manager.SetOperatorAccessAsync(id, "missing", true));
        Assert.Equal(ResourceAccessLevel.Read, (await reader.GetEffectiveAccessAsync(id))!.AccessLevel);
        Assert.Equal(new OperatorAccessChange(true, true), await manager.SetOperatorAccessAsync(id, user, true));
        Assert.Equal(ResourceAccessLevel.Operate, (await reader.GetEffectiveAccessAsync(id))!.AccessLevel);
        Assert.Equal(ResourceAccessLevel.Operate, (await manager.InspectResourceAccessAsync(id, user))!.AccessLevel);
        var capabilities = Assert.Single(await reader.GetResourceOperationCapabilitiesAsync([id])).Value;
        Assert.False(capabilities.CanManage);
        Assert.True(capabilities.CanExecuteAction(ResourceActionIds.Stop));
        await reader.ExecuteResourceActionAsync(id, ResourceActionIds.Stop);
        const string path = "/api/control-plane/v1/resources/contract%3Alifecycle/effective-access/operator";
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        using var malformed = await client.PostAsJsonAsync(path, new { identifier = user });
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        using var retry = await client.PostAsJsonAsync(path, new { identifier = user, grant = true });
        retry.EnsureSuccessStatusCode();
        Assert.True(retry.Headers.CacheControl?.Private);
        Assert.True(retry.Headers.CacheControl?.NoStore);
        Assert.DoesNotContain(user, await retry.Content.ReadAsStringAsync());
        Assert.Equal(new OperatorAccessChange(false, true), await manager.SetOperatorAccessAsync(id, user, false));
        Assert.Equal(ResourceAccessLevel.Read, (await reader.GetEffectiveAccessAsync(id))!.AccessLevel);
        Assert.False(Assert.Single(await reader.GetResourceOperationCapabilitiesAsync([id])).Value.CanExecuteAction(ResourceActionIds.Stop));
        await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(() => reader.ExecuteResourceActionAsync(id, ResourceActionIds.Stop));
        Assert.Equal([ResourceActionIds.Stop], app.Services.GetRequiredService<ContractLifecycleResourceProvider>().ExecutedActions);
        var audit = File.ReadAllText(Path.Combine(app.Environment.ContentRootPath, "Data", "access-audit.jsonl"));
        Assert.Contains("grant-operator", audit);
        Assert.Contains("revoke-operator", audit);
        Assert.DoesNotContain(user, audit);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrphanReviewRechecksOriginalScopeRegistrationAndGrantVersion(bool memory)
    {
        await using var app = await CreateIdentityProtectedAppAsync(includeLifecycleResource: true, useInMemoryIdentity: memory);
        const string id = ContractLifecycleResourceProvider.ResourceId;
        const string admin = "group-admin@example.test";
        const string user = "operator@example.test";
        const string password = "CloudShell123!";
        var declarations = app.Services.GetRequiredService<ResourceDeclarationStore>();
        declarations.AddResourceGroup("orders", "Orders");
        declarations.AddResourceGroup("billing", "Billing");
        declarations.AssignToGroup(id, "orders");
        var config = (IConfigurationRoot)app.Configuration;
        const string scope = "Authentication:RoleResourceGroups:TeamAdmin:0";
        config[scope] = "orders";
        config["Authentication:RolePermissions:TeamAdmin:0"] = CloudShellPermissions.All;
        config.Reload();
        await CreateIdentityUserAsync(app, admin, password, new Claim(ClaimTypes.Role, "TeamAdmin"));
        await CreateIdentityUserAsync(app, user, password);
        using var client = app.GetTestClient();
        var token = await GetPasswordTokenAsync(client, admin, password);
        var manager = CreateClient(app, new StaticBearerControlPlaneCredential(token), CreateOptions());
        Assert.NotNull(await manager.SetOperatorAccessAsync(id, user, true));
        Assert.NotNull(await manager.SetGroupOperatorAccessAsync("orders", user, true));
        var review = await manager.ReviewOperatorAssignmentsAsync();
        Assert.Empty(review!.Findings);
        Assert.False(review.PrincipalCheckIncomplete);
        declarations.AssignToGroup(id, "billing");
        var moved = Assert.Single((await manager.ReviewOperatorAssignmentsAsync())!.Findings);
        Assert.Equal(OperatorAssignmentIssue.RegistrationChanged, moved.Issue);
        Assert.Equal("orders", moved.ResourceGroupId);
        Assert.Equal(id, moved.ResourceId);
        config[scope] = "billing";
        config.Reload();
        Assert.Empty((await manager.ReviewOperatorAssignmentsAsync())!.Findings);
        Assert.Null(await manager.RevokeOperatorAssignmentAsync(moved.AssignmentId, moved.Issue));
        config[scope] = "orders";
        config.Reload();
        declarations.AssignToGroup(id, "orders");
        Assert.Null(await manager.RevokeOperatorAssignmentAsync(moved.AssignmentId, moved.Issue));
        Assert.NotNull(await manager.SetOperatorAccessAsync(id, user, false));
        Assert.NotNull(await manager.SetOperatorAccessAsync(id, user, true));
        declarations.AssignToGroup(id, "billing");
        Assert.Null(await manager.RevokeOperatorAssignmentAsync(moved.AssignmentId, moved.Issue));
        var replacement = Assert.Single((await manager.ReviewOperatorAssignmentsAsync())!.Findings);
        Assert.Null(await manager.RevokeOperatorAssignmentAsync(replacement.AssignmentId, OperatorAssignmentIssue.GroupMissing));
        Assert.Equal(new OperatorAccessChange(false, true),
            await manager.RevokeOperatorAssignmentAsync(replacement.AssignmentId, replacement.Issue));
        declarations.AssignToGroup(id, "orders");
        await using (var services = app.Services.CreateAsyncScope())
        {
            var users = services.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            Assert.True((await users.DeleteAsync((await users.FindByNameAsync(user))!)).Succeeded);
        }
        await CreateIdentityUserAsync(app, user, password);
        var deleted = Assert.Single((await manager.ReviewOperatorAssignmentsAsync())!.Findings);
        Assert.Null(deleted.ResourceId);
        Assert.Equal(OperatorAssignmentIssue.PrincipalMissing, deleted.Issue);
        Assert.Equal(moved.SubjectReference, deleted.SubjectReference);
        Assert.NotNull(await manager.RevokeOperatorAssignmentAsync(deleted.AssignmentId, deleted.Issue));
        Assert.Empty((await manager.ReviewOperatorAssignmentsAsync())!.Findings);
        Assert.Null(await manager.RevokeOperatorAssignmentAsync(deleted.AssignmentId, deleted.Issue));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrphanReviewAfterRestartHandlesMissingTargetsAndLegacyFiles(bool legacy)
    {
        const string admin = "owner@example.test";
        const string user = "operator@example.test";
        const string password = "CloudShell123!";
        var directory = Directory.CreateTempSubdirectory().FullName;
        async Task<RemoteControlPlane> Administrator(WebApplication app)
        {
            await CreateIdentityUserAsync(app, admin, password, new Claim(ClaimTypes.Role, "CloudShell.Administrator"));
            using var client = app.GetTestClient();
            return CreateClient(app, new StaticBearerControlPlaneCredential(
                await GetPasswordTokenAsync(client, admin, password)), CreateOptions());
        }

        await using (var app = await CreateIdentityProtectedAppAsync(true, true, dataDirectory: directory))
        {
            var manager = await Administrator(app);
            await CreateIdentityUserAsync(app, user, password);
            app.Services.GetRequiredService<ResourceDeclarationStore>().AddResourceGroup("orders", "Orders");
            Assert.NotNull(await manager.SetGroupOperatorAccessAsync("orders", user, true));
            Assert.NotNull(await manager.SetOperatorAccessAsync(ContractLifecycleResourceProvider.ResourceId, user, true));
        }
        var file = Assert.Single(Directory.GetFiles(Path.Combine(directory, "Data"), "operator-access-*.json"));
        var content = File.ReadAllText(file);
        Assert.DoesNotContain(user, content);
        if (legacy)
        {
            using var json = System.Text.Json.JsonDocument.Parse(content);
            var original = json.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetProperty("Scope").GetString());
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(original));
        }
        await using (var app = await CreateIdentityProtectedAppAsync(useInMemoryIdentity: true, dataDirectory: directory))
        {
            var manager = await Administrator(app);
            var findings = (await manager.ReviewOperatorAssignmentsAsync())!.Findings;
            Assert.Equal(2, findings.Count);
            if (legacy)
                Assert.All(findings, finding => Assert.Equal(OperatorAssignmentIssue.LegacyUnverified, finding.Issue));
            else
            {
                Assert.Contains(findings, finding => finding.Issue == OperatorAssignmentIssue.ResourceMissing);
                Assert.Contains(findings, finding => finding.Issue == OperatorAssignmentIssue.GroupMissing);
            }
            foreach (var finding in findings)
                Assert.NotNull(await manager.RevokeOperatorAssignmentAsync(finding.AssignmentId, finding.Issue));
        }
        Assert.Equal("{}", File.ReadAllText(file));
    }

    [Fact]
    public async Task RemoteGroupOperatorAccessFollowsLiveAdministrativeScope()
    {
        await using var app = await CreateIdentityProtectedAppAsync(includeLifecycleResource: true);
        const string id = ContractLifecycleResourceProvider.ResourceId;
        const string admin = "group-admin@example.test";
        const string user = "operator@example.test";
        const string password = "CloudShell123!";
        var declarations = app.Services.GetRequiredService<ResourceDeclarationStore>();
        declarations.AddResourceGroup("orders", "Orders");
        declarations.AddResourceGroup("billing", "Billing");
        declarations.AssignToGroup(id, "orders");
        var config = (IConfigurationRoot)app.Configuration;
        const string scope = "Authentication:RoleResourceGroups:TeamAdmin:0";
        config[scope] = "orders";
        config["Authentication:RolePermissions:TeamAdmin:0"] = CloudShellPermissions.All;
        config.Reload();
        await CreateIdentityUserAsync(app, admin, password, new Claim(ClaimTypes.Role, "TeamAdmin"));
        await CreateIdentityUserAsync(app, user, password);
        using var client = app.GetTestClient();
        var token = await GetPasswordTokenAsync(client, admin, password);
        var manager = CreateClient(app, new StaticBearerControlPlaneCredential(token), CreateOptions());
        var reader = CreateClient(app, new StaticBearerControlPlaneCredential(
            await GetPasswordTokenAsync(client, user, password)), CreateOptions());
        Assert.True((await manager.GetEffectiveAccessAsync(id))!.CanManageGroupOperators);
        Assert.Null(await manager.SetGroupOperatorAccessAsync("billing", user, true));
        Assert.Null(await manager.SetGroupOperatorAccessAsync("orders", "missing", true));
        Assert.Equal(new OperatorAccessChange(true, true), await manager.SetGroupOperatorAccessAsync("orders", user, true));
        Assert.Equal(new OperatorAccessChange(true, false), await manager.SetGroupOperatorAccessAsync("orders", user, true));
        var report = await reader.GetEffectiveAccessAsync(id);
        Assert.Equal(ResourceAccessLevel.Operate, report!.AccessLevel);
        Assert.False(report.CanManageGroupOperators);
        await reader.ExecuteResourceActionAsync(id, ResourceActionIds.Stop);
        config[scope] = "billing";
        config.Reload();
        Assert.Null(await manager.SetGroupOperatorAccessAsync("orders", user, false));
        Assert.Equal(ResourceAccessLevel.Operate, (await reader.GetEffectiveAccessAsync(id))!.AccessLevel);
        config[scope] = "orders";
        config.Reload();
        Assert.Equal(new OperatorAccessChange(false, true), await manager.SetGroupOperatorAccessAsync("orders", user, false));
        Assert.Null(await reader.GetEffectiveAccessAsync(id));
        var entries = File.ReadLines(Path.Combine(app.Environment.ContentRootPath, "Data", "access-audit.jsonl"))
            .Select(line => System.Text.Json.JsonSerializer.Deserialize<AccessAuditEntry>(line)!)
            .Where(e => e.Operation.EndsWith("-group-operator", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["denied", "denied", "applied", "unchanged", "denied", "applied"], entries.Select(e => e.Outcome));
        Assert.All(entries, e => { Assert.NotNull(e.GroupReference); Assert.Null(e.ResourceReference); });
    }

    [Fact]
    public async Task ScopedAdministratorChangesOperatorAccessOnRetainedSessions()
    {
        await using var app = await CreateIdentityProtectedAppAsync(includeLifecycleResource: true);
        const string id = ContractLifecycleResourceProvider.ResourceId;
        const string admin = "admin@example.test";
        const string user = "operator@example.test";
        const string password = "CloudShell123!";
        Claim Grant(string permission) => new(CloudShellAuthorizationClaimTypes.ResourcePermission,
            ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue(id, permission));
        await CreateIdentityUserAsync(app, admin, password, Grant(CloudShellPermissions.Resources.Manage),
            Grant(CloudShellPermissions.Resources.InspectAccess), Grant(CloudShellPermissions.Resources.ManageAccess));
        await CreateIdentityUserAsync(app, user, password);
        await using var lookup = app.Services.CreateAsyncScope();
        var directory = lookup.ServiceProvider.GetRequiredService<IResourceAccessPrincipalResolver>();
        var context = app.Services.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>();
        var administrator = await directory.ResolveAsync(admin, default);
        var target = await directory.ResolveAsync(user, default);
        Assert.NotNull(administrator);
        Assert.NotNull(target);
        await using var adminScope = app.Services.CreateAsyncScope();
        await using var userScope = app.Services.CreateAsyncScope();
        try
        {
            context.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = administrator };
            var manager = adminScope.ServiceProvider.GetRequiredService<IResourceManager>();
            context.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = target };
            var reader = userScope.ServiceProvider.GetRequiredService<IResourceManager>();
            Assert.True((await manager.GetEffectiveAccessAsync(id))!.CanManageOperators);
            Assert.Null(await reader.GetEffectiveAccessAsync(id));
            Assert.Null(await manager.SetOperatorAccessAsync(id, admin, true));
            Assert.Null(await manager.SetOperatorAccessAsync("other", user, true));
            var declarations = adminScope.ServiceProvider.GetRequiredService<ResourceDeclarationStore>();
            declarations.AddResourceGroup("orders", "Orders");
            declarations.AddResourceGroup("other", "Other");
            Assert.Null(await manager.SetGroupOperatorAccessAsync("orders", user, true));
            Assert.Equal(new OperatorAccessChange(true, true), await manager.SetOperatorAccessAsync(id, user, true));
            Assert.Equal(new OperatorAccessChange(true, false), await manager.SetOperatorAccessAsync(id, user, true));
            var report = await reader.GetEffectiveAccessAsync(id);
            Assert.NotNull(report);
            Assert.Equal(ResourceAccessLevel.Operate, report.AccessLevel);
            Assert.False(report.CanManageOperators);
            Assert.Contains(report.ResourcePermissions, decision => decision.Permission == CloudShellPermissions.Resources.Read &&
                decision.Sources.Any(source => source.Kind == ResourceGrantSourceKind.OperatorAssignment));
            Assert.Null(await reader.SetOperatorAccessAsync(id, admin, true));
            Assert.Equal(new OperatorAccessChange(false, true), await manager.SetOperatorAccessAsync(id, user, false));
            Assert.Null(await reader.GetEffectiveAccessAsync(id));
            Assert.Equal(new OperatorAccessChange(false, false), await manager.SetOperatorAccessAsync(id, user, false));

            var identity = (ClaimsIdentity)administrator.Identity!;
            identity.AddClaim(new Claim(CloudShellAuthorizationClaimTypes.Permission, CloudShellPermissions.All));
            identity.AddClaim(new Claim(CloudShellAuthorizationClaimTypes.ResourceGroup, "orders"));
            Assert.Null(await manager.SetGroupOperatorAccessAsync("other", user, true));
            Assert.Null(await manager.SetGroupOperatorAccessAsync("orders", admin, true));
            Assert.Equal(new OperatorAccessChange(true, true), await manager.SetGroupOperatorAccessAsync("orders", user, true));
            Assert.Null(await reader.GetEffectiveAccessAsync(id));
            declarations.AssignToGroup(id, "orders");
            Assert.True((await manager.GetEffectiveAccessAsync(id))!.CanManageGroupOperators);
            Assert.Equal(ResourceAccessLevel.Operate, (await reader.GetEffectiveAccessAsync(id))!.AccessLevel);
            declarations.AssignToGroup(id, "other");
            Assert.Null(await reader.GetEffectiveAccessAsync(id));
            declarations.AssignToGroup(id, "orders");
            Assert.Equal(new OperatorAccessChange(true, true), await manager.SetOperatorAccessAsync(id, user, true));
            var sources = (await reader.GetEffectiveAccessAsync(id))!.ResourcePermissions
                .Single(d => d.Permission == CloudShellPermissions.Resources.Read).Sources;
            Assert.Contains(sources, s => s.Kind == ResourceGrantSourceKind.GroupOperatorAssignment);
            Assert.Contains(sources, s => s.Kind == ResourceGrantSourceKind.OperatorAssignment);
            Assert.Equal(new OperatorAccessChange(false, true), await manager.SetGroupOperatorAccessAsync("orders", user, false));
            Assert.Equal(ResourceAccessLevel.Operate, (await reader.GetEffectiveAccessAsync(id))!.AccessLevel);
            Assert.Equal(new OperatorAccessChange(false, true), await manager.SetOperatorAccessAsync(id, user, false));
            Assert.Null(await reader.GetEffectiveAccessAsync(id));
        }
        finally { context.HttpContext = null; }
    }

    [Fact]
    public async Task AuditFileCannotBeWrittenInsideWebRoot()
    {
        await using var app = await CreateIdentityProtectedAppAsync(includeLifecycleResource: true, useInMemoryIdentity: true, dataDirectory: "wwwroot");
        var config = (IConfigurationRoot)app.Configuration;
        config["Authentication:RoleResourceGroups:PrivateRole:0"] = "PrivateGroup";
        config.Reload();
        Assert.False(File.Exists(Path.Combine(app.Environment.ContentRootPath, "wwwroot", "Data", "access-audit.jsonl")));
        const string admin = "admin@example.test";
        const string password = "CloudShell123!";
        await CreateIdentityUserAsync(app, admin, password, new Claim(ClaimTypes.Role, "CloudShell.Administrator"));
        var token = await GetPasswordTokenAsync(app.GetTestClient(), admin, password);
        var manager = CreateClient(app, new StaticBearerControlPlaneCredential(token), CreateOptions());
        var report = await manager.GetEffectiveAccessAsync(ContractLifecycleResourceProvider.ResourceId);
        Assert.True(report!.CanInspectPrincipals);
        Assert.False(report.CanManageOperators);
    }

    [Fact]
    public async Task DestinationAuditsOnlyRoleMappingDifferencesOnReload()
    {
        await using var app = await CreateIdentityProtectedAppAsync(useInMemoryIdentity: true, dataDirectory: "volume");
        var config = (IConfigurationRoot)app.Configuration;
        const string group = "Authentication:RoleResourceGroups:PrivateRole:0";
        config[group] = "PrivateGroup";
        config["Authentication:RolePermissions:PrivateRole:0"] = "PrivatePermission";
        config.Reload();
        config[group] = "privategroup";
        config["Authentication:RolePermissions:PrivateRole:1"] = "privatepermission";
        config.Reload();
        config[group] = "OtherGroup";
        config.Reload();

        var lines = File.ReadAllLines(Path.Combine(app.Environment.ContentRootPath, "volume", "Data", "access-audit.jsonl"));
        Assert.DoesNotContain(lines, line => line.Contains("private", StringComparison.OrdinalIgnoreCase));
        var entries = lines.Select(line => System.Text.Json.JsonSerializer.Deserialize<AccessAuditEntry>(line)!).ToArray();
        Assert.Equal(4, entries.Length);
        Assert.All(entries, e => Assert.Equal("configuration", e.Actor));
        Assert.Single(entries, e => e.PermissionReference is not null);
        var groups = entries.Where(e => e.GroupReference is not null).ToArray();
        Assert.Equal(["add-role-mapping", "remove-role-mapping", "add-role-mapping"], groups.Select(e => e.Operation));
        Assert.Equal(groups[0].GroupReference, groups[1].GroupReference);
        Assert.NotEqual(groups[1].GroupReference, groups[2].GroupReference);
    }

    [Fact]
    public async Task IdentityUserResourcePermissionClaim_CanInspectManagedResource()
    {
        await using var app = await CreateIdentityProtectedAppAsync(includeLifecycleResource: true);
        await CreateIdentityUserAsync(
            app,
            "resource.manager@example.test",
            "CloudShell123!",
            new Claim(
                CloudShellAuthenticationOptions.ResourcePermissionClaimType,
                ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue(
                    ContractLifecycleResourceProvider.ResourceId,
                    CloudShellPermissions.Resources.Manage)));
        var token = await GetPasswordTokenAsync(
            app.GetTestClient(),
            "resource.manager@example.test",
            "CloudShell123!");
        var controlPlane = CreateClient(
            app,
            new StaticBearerControlPlaneCredential(token),
            CreateOptions());

        var resource = await controlPlane.GetResourceAsync(ContractLifecycleResourceProvider.ResourceId);
        var capabilities = await controlPlane.GetResourceOperationCapabilitiesAsync(
            [ContractLifecycleResourceProvider.ResourceId]);

        Assert.NotNull(resource);
        Assert.Equal(ContractLifecycleResourceProvider.ResourceId, resource.Id);
        var capability = Assert.Single(capabilities).Value;
        Assert.True(capability.CanManage);
        Assert.True(capability.CanDelete);
    }

    private static IAccountService AccountsFor(IServiceProvider services, ClaimsPrincipal principal)
    {
        var accessor = services.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>();
        accessor.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = principal };
        try
        {
            // Capture the scoped caller before the HTTP request ends.
            _ = services.GetRequiredService<ICloudShellAuthorizationService>();
            return services.GetRequiredService<IAccountService>();
        }
        finally { accessor.HttpContext = null; }
    }

    private static string ServiceToken(WebApplication app, string role) =>
        app.Services.GetRequiredService<BuiltInAuthorityTokenService>().IssueToken(
            [new Claim(ClaimTypes.NameIdentifier, "agent"), new Claim(ClaimTypes.Role, role)], "cloudshell-control-plane", []).AccessToken;

    [Fact]
    public async Task ServiceAdministrationRequiresBearerContextAndServiceAuthority()
    {
        await using var app = await CreateIdentityProtectedAppAsync(serviceTenant: "alpha");
        using var http = app.GetTestClient();
        const string api = "/api/control-plane/v1/";
        const string path = api + "administration/service";
        http.DefaultRequestHeaders.Authorization = new("Bearer", ServiceToken(app, "CloudShell.ServiceAdministrator"));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(path)).StatusCode);
        var caller = (await http.GetFromJsonAsync<CloudShellCaller>(api + "whoami"))!;
        http.DefaultRequestHeaders.Add(CloudShellConnectionIdentity.Header, (caller.Identity with { TenantId = "beta" }).ToHeaderValue());
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync(path + "/enrollment", true)).StatusCode);
        http.DefaultRequestHeaders.Remove(CloudShellConnectionIdentity.Header);
        http.DefaultRequestHeaders.Add(CloudShellConnectionIdentity.Header, caller.Identity.ToHeaderValue());
        using var response = await http.GetAsync(path);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var report = await response.Content.ReadFromJsonAsync<ServiceTenantReport>();
        Assert.Equal("alpha", report!.Scope.TenantId);
        Assert.False(report.InvitationsPaused);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsJsonAsync(path + "/enrollment", true)).StatusCode);
        Assert.True((await http.GetFromJsonAsync<ServiceTenantReport>(path))!.InvitationsPaused);
        http.DefaultRequestHeaders.Authorization = new("Bearer", ServiceToken(app, "CloudShell.TenantAdministrator"));
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PutAsJsonAsync(path + "/enrollment", false)).StatusCode);
    }

    [Theory]
    [InlineData(TenantAccessLevel.Reader)]
    [InlineData(TenantAccessLevel.Contributor)]
    public async Task TenantInvitationsSeparateServiceSupportFromTenantMembership(TenantAccessLevel level)
    {
        await using var app = await CreateIdentityProtectedAppAsync(supportTenant: true);
        const string email = "invitee@example.test";
        const string password = "CloudShell123!";
        ClaimsPrincipal Actor(string role) => new(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "agent"), new Claim(ClaimTypes.Role, role)], "test"));

        await using var service = app.Services.CreateAsyncScope();
        _ = AccountsFor(service.ServiceProvider, Actor("CloudShell.ServiceAdministrator"));
        var support = service.ServiceProvider.GetRequiredService<IAdministrationManager>();
        Assert.True(await support.GetAdministrationAsync() is { CanReadServiceDirectory: true,
            CanReadMembers: false, CanInviteMembers: false, CanReadSettings: false });
        var usage = service.ServiceProvider.GetRequiredService<CloudShell.Abstractions.Usage.IUsageStore>();
        var now = DateTimeOffset.UtcNow;
        usage.AddSamples([new("cpu", "private-resource", 5, now, "%"), new("cpu", "private-2", 15, now, "%"),
            new("cpu", "old", 100, now.AddDays(-2), "%")]);
        var report = await support.GetAdministrationUsageAsync();
        Assert.Equal(2, report!.ReportingResources);
        Assert.Equal(new UsageMeasurement("cpu", "%", 2, 10, 15), Assert.Single(report.Measurements));
        Assert.DoesNotContain("private", System.Text.Json.JsonSerializer.Serialize(report));
        var denied = service.ServiceProvider.GetRequiredService<ITenantInvitations>();
        Assert.Null(await denied.InviteAsync(email, level));
        var authority = service.ServiceProvider.GetRequiredService<ICloudShellAuthorizationService>();
        Assert.False(authority.CanAccessResource("app", "dev", CloudShellPermissions.Resources.Manage));
        Assert.False(authority.HasPermission(CloudShellPermissions.Identity.ManageUsers));

        await using var tenant = app.Services.CreateAsyncScope();
        _ = AccountsFor(tenant.ServiceProvider, Actor("CloudShell.TenantAdministrator"));
        var directory = tenant.ServiceProvider.GetRequiredService<IAdministrationManager>();
        Assert.True(await directory.GetAdministrationAsync() is { CanReadServiceDirectory: false,
            CanReadMembers: true, CanInviteMembers: true, CanReadSettings: false });
        var tenantUsage = await directory.GetAdministrationUsageAsync();
        Assert.Equal("team", tenantUsage!.TenantId);
        Assert.Equal(report.Measurements, tenantUsage.Measurements);
        var invitations = tenant.ServiceProvider.GetRequiredService<ITenantInvitations>();
        Assert.Null(await invitations.InviteAsync(email, (TenantAccessLevel)99));
        var first = await invitations.InviteAsync(email, level);
        Assert.NotNull(first);
        Assert.Null(await invitations.InviteAsync(email, level));
        Assert.Empty(await denied.ListAsync());
        Assert.False(await denied.CancelAsync(email));
        Assert.True(await invitations.CancelAsync(email));
        var code = await invitations.InviteAsync(email, level);
        Assert.NotNull(code);
        Assert.Equal(level, Assert.Single(await invitations.ListAsync()).Level);
        Assert.DoesNotContain((await support.GetMembershipDirectoryAsync())!.Members, m => m.Identifier == email);
        await using var anonymous = app.Services.CreateAsyncScope();
        var redemption = anonymous.ServiceProvider.GetRequiredService<ITenantInvitations>();
        Assert.False(await invitations.SetInvitationsPausedAsync(true));
        Assert.True(await denied.SetInvitationsPausedAsync(true));
        Assert.True(invitations.InvitationsPaused);
        Assert.Null(await invitations.InviteAsync("paused@example.test", level));
        Assert.False(await redemption.AcceptAsync(email, code, password));
        Assert.True(await denied.SetInvitationsPausedAsync(false));
        Assert.False(invitations.InvitationsPaused);
        Assert.False(await redemption.AcceptAsync(email, first, password));
        Assert.False(await redemption.AcceptAsync(email, code, "short"));
        Assert.True(await redemption.AcceptAsync(email, code, password));
        Assert.False(await redemption.AcceptAsync(email, code, password));
        Assert.False(await invitations.CancelAsync(email));
        Assert.Empty(await invitations.ListAsync());
        var members = (await support.GetMembershipDirectoryAsync())!;
        Assert.Equal("team", members.TenantId);
        Assert.Equal("test", members.EnvironmentId);
        var member = Assert.Single(members.Members, m => m.Identifier == email);
        Assert.Equal([$"CloudShell.{level}"], member.Roles);
        using var http = app.GetTestClient();
        var token = await GetPasswordTokenAsync(http, email, password);
        var client = CreateClient(app, new StaticBearerControlPlaneCredential(token), CreateOptions());
        Assert.Null(await client.GetMembershipDirectoryAsync());
        Assert.Null(await client.GetAdministrationUsageAsync());
        Assert.Null(await client.GetAdministrationAsync());
        await client.ListResourceGroupsAsync();
        Assert.False(await denied.SetAccessAsync(email, null));
        var changed = level == TenantAccessLevel.Reader ? TenantAccessLevel.Contributor : TenantAccessLevel.Reader;
        Assert.True(await invitations.SetAccessAsync(email, changed));
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var path = "/api/control-plane/v1/environment";
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(path)).StatusCode);
        var replacement = await GetPasswordTokenAsync(app.GetTestClient(), email, password);
        http.DefaultRequestHeaders.Authorization = new("Bearer", replacement);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(path)).StatusCode);
        Assert.True(await invitations.SetAccessAsync(email, null));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(path)).StatusCode);
        Assert.True(await invitations.SetAccessAsync(email, level));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HelpDeskCanOnlyInspectOneLocalAccountAtATime(bool tenant)
    {
        await using var app = await CreateIdentityProtectedAppAsync(useInMemoryIdentity: true, supportTenant: tenant);
        const string email = "reader@example.test";
        await CreateIdentityUserAsync(app, email, "CloudShell123!");
        await using var scope = app.Services.CreateAsyncScope();
        var accounts = AccountsFor(scope.ServiceProvider, new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "agent"), new Claim(ClaimTypes.Role, "CloudShell.HelpDesk")
        ], "test")));
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var member = new IdentityUser("member@example.test") { Id = "agent", Email = "member@example.test" };
        Assert.True((await users.CreateAsync(member)).Succeeded);
        Assert.True((await users.AddToRoleAsync(member, "CloudShell.Reader")).Succeeded);
        var summary = await accounts.InspectUserAsync(member.Email);
        Assert.NotNull(summary);
        Assert.Equal(tenant ? true : (bool?)null, summary.EnvironmentMember);
        Assert.Null(summary.LockedOut);
        Assert.Equal(["CloudShell.Reader"], summary.Roles);
        Assert.Empty(await accounts.ListUsersAsync());
        Assert.False((await accounts.CreateUserAsync(new("new@example.test", "CloudShell123!", null))).Succeeded);
        Assert.Null(await accounts.InspectUserAsync("reader"));
        var result = await accounts.InspectUserAsync(email);
        if (tenant) Assert.Null(result);
        else Assert.Equal(email, result?.Email);
    }

    [Theory]
    [InlineData("CloudShell.ShellAdministrator")]
    [InlineData("CloudShell.ControlPlaneAdministrator")]
    [InlineData(null)]
    public async Task BuiltInAccountService_DeniesAdministrationWithoutIdentityPermission(string? role)
    {
        await using var app = await CreateIdentityProtectedAppAsync(useInMemoryIdentity: true);
        await CreateIdentityUserAsync(app, "existing@example.test", "CloudShell123!");
        await using var scope = app.Services.CreateAsyncScope();
        var accounts = AccountsFor(scope.ServiceProvider, new ClaimsPrincipal(role is null
            ? new ClaimsIdentity()
            : new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "test")));
        Assert.Empty(await accounts.ListUsersAsync());
        Assert.Null(await accounts.InspectUserAsync("existing@example.test"));
        var result = await accounts.CreateUserAsync(new("admin@example.test", "CloudShell123!", "CloudShell.Administrator"));
        Assert.False(result.Succeeded);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        Assert.Null(await users.FindByNameAsync("admin@example.test"));
    }

    [Fact]
    public async Task BuiltInAccountService_CreatesLocalPermissionTestUser()
    {
        await using var app = await CreateIdentityProtectedAppAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var accounts = AccountsFor(scope.ServiceProvider, new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(CloudShellAuthorizationClaimTypes.Permission, CloudShellPermissions.Identity.ManageUsers)
        ], "test")));

        Assert.Equal(CloudShellLocalUserStoreKind.Persistent, accounts.LocalUserStoreKind);

        var result = await accounts.CreateUserAsync(new CreateCloudShellAccountUserRequest(
            "reader@example.test",
            "CloudShell123!",
            "CloudShell.Reader",
            [
                new(
                    CloudShellAuthenticationOptions.ResourceGroupClaimType,
                    CloudShellPermissions.All),
                new(
                    CloudShellAuthenticationOptions.ResourcePermissionClaimType,
                    ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue(
                        ContractLifecycleResourceProvider.ResourceId,
                        CloudShellPermissions.Resources.Manage))
            ]));
        var summary = await accounts.InspectUserAsync("reader@example.test");
        Assert.NotNull(summary);
        Assert.False(summary.LockedOut);
        Assert.Equal(["CloudShell.Reader"], summary.Roles);
        var users = await accounts.ListUsersAsync();

        Assert.True(result.Succeeded, string.Join(", ", result.Errors));
        var user = Assert.Single(users, user => user.Email == "reader@example.test");
        Assert.Equal(["CloudShell.Reader"], user.Roles);
        Assert.Contains(
            user.Claims,
            claim => claim.Type == CloudShellAuthenticationOptions.ResourceGroupClaimType &&
                     claim.Value == CloudShellPermissions.All);
        Assert.Contains(
            user.Claims,
            claim => claim.Type == CloudShellAuthenticationOptions.ResourcePermissionClaimType &&
                     claim.Value == ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue(
                         ContractLifecycleResourceProvider.ResourceId,
                         CloudShellPermissions.Resources.Manage));
    }

    [Fact]
    public async Task BuiltInAccountService_ReportsInMemoryLocalUserStore()
    {
        await using var app = await CreateIdentityProtectedAppAsync(useInMemoryIdentity: true);
        await using var scope = app.Services.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<CloudShellAccountService>();

        Assert.Equal(CloudShellLocalUserStoreKind.InMemory, accounts.LocalUserStoreKind);
    }

    [Fact]
    public async Task BuiltInIdentityPasswordGrant_RejectsUserNameByDefault()
    {
        await using var app = await CreateIdentityProtectedAppAsync(
            configureInMemoryIdentity: identity =>
            {
                identity.Users.Add(
                    "alice",
                    password: "CloudShell123!",
                    displayName: "Alice Local Developer",
                    email: "alice@example.test");
            });

        using var response = await PostPasswordTokenAsync(
            app.GetTestClient(),
            "alice",
            "CloudShell123!");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<TokenErrorResponse>();
        Assert.Equal("invalid_grant", error?.Error);
        Assert.Equal("The email or password is invalid.", error?.Description);
    }

    [Fact]
    public async Task BuiltInIdentityPasswordGrant_AllowsUserNameWhenPolicyIsEnabled()
    {
        await using var app = await CreateIdentityProtectedAppAsync(
            allowUserNameSignIn: true,
            configureInMemoryIdentity: identity =>
            {
                identity.Users.Add(
                    "alice",
                    password: "CloudShell123!",
                    displayName: "Alice Local Developer",
                    email: "alice@example.test");
            });

        var token = await GetPasswordTokenAsync(
            app.GetTestClient(),
            "alice",
            "CloudShell123!");

        Assert.False(string.IsNullOrWhiteSpace(token));
    }

    [Fact]
    public async Task EmptyCredential_CannotCallProtectedControlPlane()
    {
        await using var app = await CreateProtectedAppAsync();
        var controlPlane = CreateClient(
            app,
            new EmptyControlPlaneCredential(),
            CreateOptions());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => controlPlane.ListResourceGroupsAsync());
    }

    private static RemoteControlPlane CreateClient(
        WebApplication app,
        ControlPlaneCredential credential,
        RemoteControlPlaneOptions options)
    {
        var handler = new ControlPlaneAuthenticationHandler(
            credential,
            Options.Create(options))
        {
            InnerHandler = app.GetTestServer().CreateHandler()
        };
        var client = new HttpClient(handler)
        {
            BaseAddress = options.BaseAddress
        };
        return new RemoteControlPlane(client);
    }

    private static RemoteControlPlaneOptions CreateOptions(
        Action<RemoteControlPlaneCredentialOptions>? configureCredential = null)
    {
        var options = new RemoteControlPlaneOptions
        {
            BaseAddress = new Uri("http://localhost")
        };
        configureCredential?.Invoke(options.Credential);
        return options;
    }

    internal static async Task<WebApplication> CreateProtectedAppAsync(bool includeLifecycleResource = false,
        string? environment = null, string member = "cloudshell-test", string? externalIssuer = null,
        Action<IConfiguration>? configure = null)
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(contentRoot);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            // Each test has a fresh content root and fixed in-memory settings.
            Args = ["--hostBuilder:reloadConfigOnChange=false"],
            ContentRootPath = contentRoot,
            EnvironmentName = "Development"
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Enabled"] = "true",
            ["Authentication:Mode"] = "Secret",
            ["Authentication:Secret"] = "local-development-dashboard-secret",
            ["Authentication:BuiltInAuthority:Enabled"] = "true",
            ["Authentication:BuiltInAuthority:Issuer"] = "http://localhost",
            ["Authentication:BuiltInAuthority:Audience"] = "cloudshell-control-plane",
            ["Authentication:BuiltInAuthority:Clients:cloudshell-test:Secret"] =
                "local-development-client-secret",
            ["Authentication:BuiltInAuthority:Clients:cloudshell-test:Scopes:0"] =
                "ControlPlane.Access",
            ["Authentication:BuiltInAuthority:Clients:cloudshell-test:Roles:0"] =
                "CloudShell.Administrator",
            ["Authentication:BuiltInAuthority:Clients:cloudshell-lifecycle:Secret"] =
                "local-development-lifecycle-secret",
            ["Authentication:BuiltInAuthority:Clients:cloudshell-lifecycle:Scopes:0"] =
                "ControlPlane.Access",
            ["Authentication:BuiltInAuthority:Clients:cloudshell-lifecycle:ResourcePermissions:0:ResourceId"] =
                ContractLifecycleResourceProvider.ResourceId,
            ["Authentication:BuiltInAuthority:Clients:cloudshell-lifecycle:ResourcePermissions:0:Permission"] =
                CloudShellPermissions.Resources.Read,
            ["Authentication:BuiltInAuthority:Clients:cloudshell-lifecycle:ResourcePermissions:1:ResourceId"] =
                ContractLifecycleResourceProvider.ResourceId,
            ["Authentication:BuiltInAuthority:Clients:cloudshell-lifecycle:ResourcePermissions:1:Permission"] =
                CloudShellPermissions.Resources.Actions.Lifecycle,
            ["Authentication:BuiltInAuthority:Clients:cloudshell-resource-manager:Secret"] =
                "local-development-resource-manager-secret",
            ["Authentication:BuiltInAuthority:Clients:cloudshell-resource-manager:Scopes:0"] =
                "ControlPlane.Access",
            ["Authentication:BuiltInAuthority:Clients:cloudshell-resource-manager:ResourcePermissions:0:ResourceId"] =
                ContractLifecycleResourceProvider.ResourceId,
            ["Authentication:BuiltInAuthority:Clients:cloudshell-resource-manager:ResourcePermissions:0:Permission"] =
                CloudShellPermissions.Resources.Manage,
            ["Persistence:Provider"] = "Sqlite",
            ["Persistence:ConnectionString"] = "Data Source=Data/cloudshell-client-auth.db",
            ["Identity:BuiltIn:Persistence:Provider"] = "Sqlite",
            ["Identity:BuiltIn:Persistence:ConnectionString"] = "Data Source=Data/identity-client-auth.db"
        });

        if (environment is not null)
        {
            const string section = "CloudShell:EnvironmentAccess:";
            builder.Configuration[section + "TenantId"] = "acme";
            builder.Configuration[section + "EnvironmentId"] = environment;
            builder.Configuration[section + "Members:0:Issuer"] = externalIssuer ?? "http://localhost";
            builder.Configuration[section + "Members:0:Subject"] = member;
            builder.Configuration[section + "Members:0:EnvironmentIds:0"] = "test";
        }
        if (externalIssuer is not null)
        {
            builder.Configuration["Authentication:Mode"] = "External";
            builder.Configuration["Authentication:DefaultScheme"] = "Directory";
            builder.Configuration["Authentication:ChallengeScheme"] = "Directory";
            builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, DirectoryHandler>("Directory", _ => { });
        }

        configure?.Invoke(builder.Configuration);
        var controlPlane = builder.AddCloudShellControlPlane();
        if (includeLifecycleResource)
        {
            builder.Services.AddSingleton<ContractLifecycleResourceProvider>();
            builder.Services.AddSingleton<IResourceProvider>(serviceProvider =>
                serviceProvider.GetRequiredService<ContractLifecycleResourceProvider>());
            controlPlane.DefineResources(resources =>
            {
                resources.Declare(
                    ContractLifecycleResourceProvider.ProviderId,
                    ContractLifecycleResourceProvider.ResourceId);
            });
        }

        var app = builder.Build();
        await app.UseCloudShellControlPlaneAsync();
        app.MapCloudShellControlPlane();
        await app.StartAsync();
        return app;
    }

    private static async Task<WebApplication> CreateIdentityProtectedAppAsync(
        bool includeLifecycleResource = false,
        bool useInMemoryIdentity = false,
        bool allowUserNameSignIn = false,
        Action<InMemoryIdentitySetupOptions>? configureInMemoryIdentity = null,
        string? dataDirectory = null, bool cliLogin = false, bool supportTenant = false, string? serviceTenant = null)
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(contentRoot);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            // Each test has a fresh content root and fixed in-memory settings.
            Args = ["--hostBuilder:reloadConfigOnChange=false"],
            ContentRootPath = contentRoot,
            EnvironmentName = "Development"
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Enabled"] = "true",
            ["Authentication:Mode"] = "Identity",
            ["Authentication:BuiltInAuthority:Enabled"] = "true",
            ["Authentication:BuiltInAuthority:Issuer"] = "http://localhost",
            ["Authentication:BuiltInAuthority:Audience"] = "cloudshell-control-plane",
            ["Authentication:BuiltInAuthority:Clients:cloudshell-ui:Secret"] =
                "local-development-ui-secret",
            ["Authentication:BuiltInAuthority:Clients:cloudshell-ui:Scopes:0"] =
                "ControlPlane.Access",
            ["Authentication:BuiltInIdentity:AllowUserNameSignIn"] =
                allowUserNameSignIn.ToString(),
            ["Persistence:Provider"] = "Sqlite",
            ["Persistence:ConnectionString"] = "Data Source=Data/cloudshell-client-identity-auth.db",
            ["Identity:BuiltIn:Persistence:Provider"] = "Sqlite",
            ["Identity:BuiltIn:Persistence:ConnectionString"] = "Data Source=Data/identity-client-identity-auth.db"
        });

        if (serviceTenant is not null)
        {
            builder.Configuration["CloudShell:EnvironmentAccess:Members:1:Issuer"] = "https://directory.example";
            builder.Configuration["CloudShell:EnvironmentAccess:Members:1:Subject"] = $"{serviceTenant}-user";
            builder.Configuration["CloudShell:EnvironmentAccess:Members:1:EnvironmentIds:0"] = "test";
            builder.Configuration["CloudShell:Installation:Id"] = "team";
            builder.Configuration["CloudShell:EnvironmentAccess:TenantId"] = serviceTenant;
            builder.Configuration["CloudShell:EnvironmentAccess:EnvironmentId"] = "test";
            builder.Configuration["CloudShell:EnvironmentAccess:Members:0:Issuer"] = "http://localhost";
            builder.Configuration["CloudShell:EnvironmentAccess:Members:0:Subject"] = "agent";
            builder.Configuration["CloudShell:EnvironmentAccess:Members:0:EnvironmentIds:0"] = "test";
        }

        if (supportTenant)
        {
            builder.Configuration["CloudShell:EnvironmentAccess:TenantId"] = "team";
            builder.Configuration["CloudShell:EnvironmentAccess:EnvironmentId"] = "test";
            builder.Configuration["CloudShell:EnvironmentAccess:Members:0:Issuer"] = ClaimsIdentity.DefaultIssuer;
            builder.Configuration["CloudShell:EnvironmentAccess:Members:0:Subject"] = "agent";
            builder.Configuration["CloudShell:EnvironmentAccess:Members:0:EnvironmentIds:0"] = "test";
        }

        if (cliLogin)
        {
            builder.Configuration["Authentication:CliLogin:Enabled"] = "true";
            builder.Configuration["CloudShell:Installation:Id"] = "team";
            builder.Configuration["CloudShell:EnvironmentId"] = "test";
        }

        if (dataDirectory is not null)
        {
            builder.Configuration[CloudShellDataDirectory.ConfigurationKey] = dataDirectory;
            builder.Configuration["CloudShell:InstanceId"] = "test-destination";
        }
        var controlPlane = builder.AddCloudShellControlPlane();
        if (useInMemoryIdentity || configureInMemoryIdentity is not null)
        {
            controlPlane.ConfigureInMemoryIdentity(identity =>
            {
                configureInMemoryIdentity?.Invoke(identity);
            });
        }

        if (includeLifecycleResource)
        {
            builder.Services.AddSingleton<ContractLifecycleResourceProvider>();
            builder.Services.AddSingleton<IResourceProvider>(serviceProvider =>
                serviceProvider.GetRequiredService<ContractLifecycleResourceProvider>());
            controlPlane.DefineResources(resources =>
            {
                resources.Declare(
                    ContractLifecycleResourceProvider.ProviderId,
                    ContractLifecycleResourceProvider.ResourceId);
            });
        }

        var app = builder.Build();
        await app.UseCloudShellControlPlaneAsync();
        app.MapCloudShellControlPlane();
        await app.StartAsync();
        return app;
    }

    private static async Task CreateIdentityUserAsync(
        WebApplication app,
        string userName,
        string password,
        params Claim[] claims)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var user = new IdentityUser
        {
            UserName = userName,
            Email = userName,
            EmailConfirmed = true
        };
        var createResult = await userManager.CreateAsync(user, password);
        Assert.True(
            createResult.Succeeded,
            string.Join(", ", createResult.Errors.Select(error => error.Description)));

        foreach (var claim in claims)
        {
            var claimResult = await userManager.AddClaimAsync(user, claim);
            Assert.True(
                claimResult.Succeeded,
                string.Join(", ", claimResult.Errors.Select(error => error.Description)));
        }
    }

    private static async Task<string> GetTokenAsync(
        HttpClient client,
        string clientId = "cloudshell-test",
        string clientSecret = "local-development-client-secret")
    {
        var response = await client.PostAsync(
            "/api/auth/v1/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["scope"] = "ControlPlane.Access"
            }));
        response.EnsureSuccessStatusCode();

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
        return token?.AccessToken ??
            throw new InvalidOperationException("The token endpoint returned no access token.");
    }

    private static async Task<string> GetPasswordTokenAsync(
        HttpClient client,
        string userName,
        string password)
    {
        using var response = await PostPasswordTokenAsync(client, userName, password);
        response.EnsureSuccessStatusCode();

        var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
        return token?.AccessToken ??
            throw new InvalidOperationException("The token endpoint returned no access token.");
    }

    private static Task<HttpResponseMessage> PostPasswordTokenAsync(
        HttpClient client,
        string userName,
        string password) =>
        client.PostAsync(
            "/api/auth/v1/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["client_id"] = "cloudshell-ui",
                ["client_secret"] = "local-development-ui-secret",
                ["username"] = userName,
                ["password"] = password,
                ["scope"] = "ControlPlane.Access"
            }));

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("token_type")] string TokenType,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("scope")] string? Scope);

    private sealed record TokenErrorResponse(
        [property: JsonPropertyName("error")] string Error,
        [property: JsonPropertyName("error_description")] string Description);

    private sealed class TestCloudShellResourceCredential(string token) : CloudShellResourceCredential
    {
        public IReadOnlyList<string> RequestedScopes { get; private set; } = [];

        public override ValueTask<CloudShellResourceAccessToken> GetTokenAsync(
            CloudShellResourceTokenRequest request,
            CancellationToken cancellationToken = default)
        {
            RequestedScopes = request.Scopes.ToArray();
            return ValueTask.FromResult(
                new CloudShellResourceAccessToken(
                    token,
                    DateTimeOffset.UtcNow.AddMinutes(5)));
        }
    }

    private sealed class ContractLifecycleResourceProvider : IResourceProvider, IResourceProcedureProvider
    {
        public const string ProviderId = "contract.lifecycle";
        public const string ResourceId = "contract:lifecycle";

        public string Id => ProviderId;

        public string DisplayName => "Contract Lifecycle";

        public List<string> ExecutedActions { get; } = [];

        public IReadOnlyList<Resource> GetResources() =>
        [
            new(
                ResourceId,
                "Contract Lifecycle",
                "Lifecycle",
                DisplayName,
                "local",
                ResourceState.Running,
                [],
                "1.0",
                DateTimeOffset.UtcNow,
                [],
                TypeId: "contract.lifecycle",
                ResourceClass: ResourceClass.Executable,
                Actions:
                [
                    ResourceAction.Stop,
                    ResourceAction.Restart
                ])
        ];

        public Task<ResourceProcedureResult> DeleteAsync(
            ResourceProcedureContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ResourceProcedureResult.Completed($"Deleted {context.Resource.Id}."));

        public Task<ResourceProcedureResult> ExecuteActionAsync(
            ResourceProcedureContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default)
        {
            ExecutedActions.Add(action.Id);
            return Task.FromResult(ResourceProcedureResult.Completed($"Executed {action.Id}.") with
            {
                Signals = [ResourceProcedureSignal.Warning("Contract warning.")]
            });
        }
    }

    private sealed class TestServerHttpClientFactory(WebApplication app) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            var client = app.GetTestClient();
            client.BaseAddress = new Uri("http://localhost");
            return client;
        }
    }
}
