using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceManager.Identity;
using CloudShell.ResourceModel;
using CloudShell.ThirdPartyIdentity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.Sample.Tests;

public sealed class LiveKeycloakIdentitySetupTests
{
    [Fact]
    public async Task ProviderErrors_DoNotExposeResponseBodies()
    {
        using var services = new ServiceCollection()
            .AddHttpClient().AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .BuildServiceProvider();
        var handler = new KeycloakResourceIdentityProvisioner(new ErrorClientFactory(), services.GetRequiredService<IConfiguration>());
        var result = await handler.SetupAsync(new ResourceIdentityProviderSetupRequest(
            new ResourceIdentityProviderDefinition("test", "Keycloak", ResourceIdentityProviderKind.Oidc)));
        var diagnostic = Assert.Single(result.SetupDiagnostics);
        Assert.Equal(ResourceIdentityProvisioningDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.DoesNotContain("private-response-value", diagnostic.Message);
    }

    private sealed class ErrorClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new ErrorHandler());
    }
    private sealed class ErrorHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest)
            { Content = new StringContent("private-response-value") });
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    public async Task SharedSetup_ConfiguresLiveKeycloakAndCanBeRetried()
    {
        var name = "cloudshell-identity-test-" + Guid.NewGuid().ToString("N");
        var password = Guid.NewGuid().ToString("N");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = timeout.Token;
        try
        {
            await Docker(ct, "run", "-d", "--name", name, "-p", "127.0.0.1::8080",
                "-e", "KC_BOOTSTRAP_ADMIN_USERNAME=admin", "-e", "KC_BOOTSTRAP_ADMIN_PASSWORD=" + password,
                "quay.io/keycloak/keycloak:26.2", "start-dev");
            var port = (await Docker(ct, "port", name, "8080/tcp")).Trim().Split(':')[^1];
            var address = "http://127.0.0.1:" + port;
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var ready = await client.GetAsync("/realms/master/.well-known/openid-configuration", ct);
                    if (ready.IsSuccessStatusCode) break;
                }
                catch (HttpRequestException) { }
                await Task.Delay(500, ct);
            }
            using var tokenResponse = await client.PostAsync("/realms/master/protocol/openid-connect/token",
                new FormUrlEncodedContent(new Dictionary<string, string>
                { ["grant_type"] = "password", ["client_id"] = "admin-cli", ["username"] = "admin", ["password"] = password }), ct);
            tokenResponse.EnsureSuccessStatusCode();
            var token = await tokenResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("access_token").GetString());
            using var realm = await client.PostAsJsonAsync("/admin/realms", new { realm = "test", enabled = true }, ct);
            realm.EnsureSuccessStatusCode();
            using var created = await client.PostAsJsonAsync("/admin/realms/test/clients", new
            { clientId = "cloudshell-ui", enabled = true, protocol = "openid-connect", publicClient = true }, ct);
            created.EnsureSuccessStatusCode();
            var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Keycloak:AdminUsername"] = "admin", ["Keycloak:AdminPassword"] = password }).Build();
            var services = new ServiceCollection();
            services.AddHttpClient();
            services.AddSingleton<IConfiguration>(settings);
            services.AddSingleton<IResourceIdentityProviderSetupHandler, KeycloakResourceIdentityProvisioner>();
            services.AddSingleton(new ResourceDeclarationStore());
            services.AddSingleton(new ResourceIdentityProviderCatalog([new("identity:test", "Keycloak", ResourceIdentityProviderKind.Oidc,
                new Dictionary<string, string> { ["Provider"] = "Keycloak", ["AdminBaseAddress"] = address, ["Realm"] = "test" },
                ProvisioningResourceId: "cloudshell.identity-provisioning:test")]));
            services.AddScoped<ResourceIdentityProviderSetupService>();
            services.AddScoped<IResourceIdentityProviderSetupCoordinator>(p => p.GetRequiredService<ResourceIdentityProviderSetupService>());
            services.AddHostIdentityProvisioningRuntime();
            await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            var type = new IdentityProvisioningResourceTypeProvider();
            var resource = new ResourceResolver([IdentityProvisioningResourceTypeProvider.ClassDefinition], [type.TypeDefinition])
                .Resolve(new CloudShell.ResourceModel.ResourceState("test", type.TypeId,
                    ResourceId: "cloudshell.identity-provisioning:test",
                    Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                    { [IdentityProvisioningResourceTypeProvider.Attributes.IdentityProviderId] = "identity:test" }));
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var diagnostics = await provider.GetRequiredService<IIdentityProvisioningSetupHandler>().SetupAsync(resource, ct);
                Assert.DoesNotContain(diagnostics, d => d.Severity != ResourceDefinitionDiagnosticSeverity.Information);
            }
            var clients = await client.GetFromJsonAsync<JsonElement>("/admin/realms/test/clients?clientId=cloudshell-ui", ct);
            var id = clients[0].GetProperty("id").GetString();
            var mappers = await client.GetFromJsonAsync<JsonElement>($"/admin/realms/test/clients/{id}/protocol-mappers/models", ct);
            var mapper = Assert.Single(mappers.EnumerateArray(), m => m.GetProperty("name").GetString() == "realm roles");
            Assert.Equal("oidc-usermodel-realm-role-mapper", mapper.GetProperty("protocolMapper").GetString());
            Assert.Equal("true", mapper.GetProperty("config").GetProperty("access.token.claim").GetString());
        }
        finally { await Docker(CancellationToken.None, "rm", "-f", name); }
    }

    internal static async Task<string> Docker(CancellationToken ct, params string[] arguments)
    {
        var info = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        try { await process.WaitForExitAsync(ct); }
        catch { process.Kill(true); throw; }
        await error; // Never include command arguments or provider response bodies in test output.
        Assert.Equal(0, process.ExitCode);
        return await output;
    }
}
