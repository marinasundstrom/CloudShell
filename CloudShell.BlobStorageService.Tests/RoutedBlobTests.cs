using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Shell;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.Client;
using CloudShell.ControlPlane.Providers.UI.BlobStorage;
using CloudShell.Hosting.ResourceManager;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Options;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Grants = CloudShell.Abstractions.Authorization.BlobContainerResourceOperationPermissions;

namespace CloudShell.BlobStorageService.Tests;

public sealed partial class BlobServiceTests
{
    private const string OrdersId = "cloudshell.blob-container:orders";

    private sealed class Login : AuthenticationStateProvider
    {
        private readonly AuthenticationState state = new(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "alice", ClaimValueTypes.String, Issuer)], "test")));
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(state);
        public void End() => NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(new ClaimsPrincipal())));
    }

    private sealed class Tokens(BuiltInAuthorityTokenService authority) : IDelegatedEnvironmentTokenProvider
    {
        public bool CanWrite { get; set; } = true;
        public ValueTask<string> GetAccessTokenAsync(ClaimsPrincipal caller, ControlPlaneEnvironmentConnection destination,
            CancellationToken cancellationToken) => ValueTask.FromResult(Issue(destination.Id, caller.FindFirst("sub")!.Value));

        public string Issue(string destination, string subject)
        {
            var claims = new List<Claim>
            {
                new("sub", subject),
                new(CloudShellAuthorizationClaimTypes.ResourceGroup, "team"),
                new(CloudShellAuthorizationClaimTypes.Permission, CloudShellPermissions.Resources.Read),
                new(CloudShellAuthorizationClaimTypes.Permission, CloudShellPermissions.ResourceGroups.Read),
                new(CloudShellAuthorizationClaimTypes.Permission, Grants.Read)
            };
            if (CanWrite && destination == "test") claims.Add(new(CloudShellAuthorizationClaimTypes.Permission, Grants.Write));
            return authority.IssueToken(claims, destination, []).AccessToken;
        }
    }

    [Fact]
    public async Task RoutedBlobTransfersStayWithinTheAdmittedDestinationAndLogin()
    {
        using var tls = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", tls, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddHours(1));
        HttpClientHandler Handler() => new()
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
            ServerCertificateCustomValidationCallback = (_, peer, _, _) => cert.Equals(peer)
        };
        Task<WebApplication> Start(string id) => StartManagedAsync(id, config =>
        {
            config["CloudShell:ResourceStorage:Root"] = root.CreateSubdirectory("shared").FullName;
            config["CloudShell:ResourceStorage:FilesRoot"] = root.CreateSubdirectory("mounted").FullName;
            config["CloudShell:EnvironmentAccess:TenantId"] = "acme";
            config["CloudShell:EnvironmentAccess:EnvironmentId"] = id;
            config["CloudShell:EnvironmentAccess:Members:0:Issuer"] = Issuer;
            config["CloudShell:EnvironmentAccess:Members:0:Subject"] = "alice";
            config["CloudShell:EnvironmentAccess:Members:0:EnvironmentIds:0"] = id;
            config["Authentication:ServiceBearer:Enabled"] = "true";
            config["Authentication:ServiceBearer:Issuer"] = Issuer;
            config["Authentication:ServiceBearer:Audience"] = id;
            config["Authentication:ServiceBearer:SigningKeyPem"] = key.ExportSubjectPublicKeyInfoPem();
        }, cert);
        await using var test = await Start("test");
        await using var prod = await Start("prod");
        var testAddress = test.Urls.Single();
        var prodAddress = prod.Urls.Single();
        using var authority = new BuiltInAuthorityTokenService(Options.Create(new CloudShellAuthenticationOptions
        {
            BuiltInAuthority = new() { Issuer = Issuer, SigningKeyPem = key.ExportPkcs8PrivateKeyPem() }
        }));
        var services = new ServiceCollection();
        services.AddSingleton(authority);
        services.AddScoped<AuthenticationStateProvider, Login>();
        services.AddControlPlaneEnvironmentCatalog(options =>
        {
            options.DefaultEnvironmentId = "test";
            options.Environments =
            [
                new() { Id = "test", DisplayName = "Test", ConnectionProfile = "test", BaseAddress = new(testAddress) },
                new() { Id = "prod", DisplayName = "Production", ConnectionProfile = "prod", BaseAddress = new(prodAddress) }
            ];
        }).AddDelegatedEnvironmentAccess<Tokens>(new()
        {
            TenantId = "acme",
            Members = [new() { Issuer = Issuer, Subject = "alice", EnvironmentIds = ["test", "prod"] }]
        }).AddEnvironmentRoutedControlPlane(new Dictionary<string, string>
        {
            ["test"] = "https://test.shell.example.org", ["prod"] = "https://prod.shell.example.org"
        });
        services.AddHttpClient("CloudShell.Environment.Transport").ConfigurePrimaryHttpMessageHandler(Handler);
        services.AddBlobStorageConnections();
        await using var provider = services.BuildServiceProvider();
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();
        async Task<IBlobStorageConnection> Bind(IServiceProvider scope, string id, string address)
        {
            Assert.Null(scope.GetProviderAdapter<IBlobStorageConnection>());
            Assert.True(await scope.GetRequiredService<ICloudShellEnvironmentBinding>().BindAsync(new($"https://{id}.shell.example.org")));
            var resource = await scope.GetRequiredService<IResourceManager>().GetResourceAsync(OrdersId);
            Assert.Equal(address, resource!.ResourceAttributes["endpoint"]);
            return scope.GetProviderAdapter<IBlobStorageConnection>()!;
        }
        var a = await Bind(first.ServiceProvider, "test", testAddress);
        var b = await Bind(second.ServiceProvider, "prod", prodAddress);
        Assert.Null(a.Connect(OrdersId, prodAddress, Grants.Read));
        Assert.Null(b.Connect(OrdersId, testAddress, Grants.Read));
        using var writer = a.Connect(OrdersId, testAddress, Grants.Write)!;
        using var reader = a.Connect(OrdersId, testAddress, Grants.Read)!;
        using var prodReader = b.Connect(OrdersId, prodAddress, Grants.Read)!;
        using var prodWriter = b.Connect(OrdersId, prodAddress, Grants.Write)!;
        (await writer.PutAsync(Content, new StringContent("test-only"))).EnsureSuccessStatusCode();
        Assert.Equal("test-only", await reader.GetStringAsync(Content));
        var file = Assert.Single(root.GetFiles("*.blob", SearchOption.AllDirectories));
        Assert.StartsWith(root.CreateSubdirectory("mounted").FullName, file.FullName);
        Assert.Equal("test-only", await File.ReadAllTextAsync(file.FullName));
        Assert.Empty(root.CreateSubdirectory("mounted").GetFiles("*.db", SearchOption.AllDirectories));
        Assert.Equal(HttpStatusCode.NotFound, (await prodReader.GetAsync(Content)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await prodWriter.PutAsync(Content, new StringContent("denied"))).StatusCode);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.GetAsync("/api/control-plane/v1/resources"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reader.DeleteAsync(Content));
        var tokens = (Tokens)first.ServiceProvider.GetRequiredService<IDelegatedEnvironmentTokenProvider>();
        tokens.CanWrite = false;
        Assert.Equal(HttpStatusCode.NotFound, (await writer.PutAsync(Content, new StringContent("denied"))).StatusCode);
        using var direct = new HttpClient(Handler()) { BaseAddress = new(testAddress) };
        direct.DefaultRequestHeaders.Authorization = new("Bearer", tokens.Issue("prod", "alice"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await direct.GetAsync(Content)).StatusCode);
        direct.DefaultRequestHeaders.Authorization = new("Bearer", tokens.Issue("test", "outsider"));
        Assert.Equal(HttpStatusCode.NotFound, (await direct.GetAsync(Content)).StatusCode);
        ((Login)first.ServiceProvider.GetRequiredService<AuthenticationStateProvider>()).End();
        Assert.Null(a.Connect(OrdersId, testAddress, Grants.Read));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.GetAsync(Content));
        (await prodReader.GetAsync(Path)).EnsureSuccessStatusCode();
    }
}
