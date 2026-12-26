using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Usage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace CloudShell.ControlPlane.Client.Tests;

public sealed partial class RemoteControlPlaneAuthenticationTests
{
    private static ServiceDestination Destination(string id, string tenant) => new()
    {
        Id = id, InstallationId = "team", EnvironmentId = "test", TenantId = tenant,
        BaseAddress = new Uri($"https://{id}.example.test/"), ConnectionProfile = id
    };

    [Fact]
    public void ServiceAdministrationCatalogRejectsInvalidOrAmbiguousAssignments()
    {
        var alpha = Destination("a", "alpha");
        Assert.Throws<ArgumentException>(() => new ServiceCatalog([alpha, Destination("b", "alpha")]));
        Assert.Throws<ArgumentException>(() => new ServiceCatalog([alpha, Destination("A", "other")]));
        foreach (var address in new[] { "http://localhost/", "https://user@host/", "https://host/?query" })
        {
            alpha.BaseAddress = new Uri(address);
            Assert.Throws<ArgumentException>(() => new ServiceCatalog([alpha]));
        }
    }

    [Fact]
    public async Task ServiceAdministrationSeparatesTwoTenantsWithTheSameEnvironmentName()
    {
        await using var a = await CreateIdentityProtectedAppAsync(serviceTenant: "alpha");
        await using var b = await CreateIdentityProtectedAppAsync(serviceTenant: "beta");
        a.Services.GetRequiredService<IUsageStore>().AddSamples([new("requests", "private-a", 10, DateTimeOffset.UtcNow)]);
        b.Services.GetRequiredService<IUsageStore>().AddSamples([new("requests", "private-b", 20, DateTimeOffset.UtcNow)]);
        var tokens = new ServiceTokens(a, b);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<AuthenticationStateProvider>(tokens);
        services.AddSingleton<ICloudShellAuthorizationService>(tokens);
        services.AddSingleton<IDelegatedEnvironmentTokenProvider>(tokens);
        services.AddServiceAdministration([Destination("a", "alpha"), Destination("b", "beta"), Destination("wrong", "gamma")]);
        services.AddHttpClient(ServiceAdministration.TransportName).ConfigurePrimaryHttpMessageHandler(
            () => new Destinations(a.GetTestServer().CreateHandler(), b.GetTestServer().CreateHandler()));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        Assert.Null(scope.ServiceProvider.GetService<IResourceManager>());
        Assert.Null(scope.ServiceProvider.GetService<IControlPlane>());
        var service = scope.ServiceProvider.GetRequiredService<IServiceAdministration>();
        var list = await service.ListAsync();
        Assert.True(list.Incomplete);
        Assert.Equal(["alpha", "beta"], list.Targets.Select(t => t.Scope.TenantId));
        Assert.False(await service.SetInvitationsPausedAsync("wrong", true));
        Assert.Null(await service.InspectAsync("https://a.example.test"));
        var first = await service.InspectAsync("a");
        Assert.Equal("alpha", first!.Directory.TenantId);
        Assert.Contains(first.Directory.Members, m => m.Identifier == "alpha-user");
        Assert.DoesNotContain(first.Directory.Members, m => m.Identifier == "beta-user");
        Assert.Equal(10, Assert.Single(first.Usage!.Measurements).Average);
        Assert.False(first.InvitationsPaused);
        Assert.True(await service.SetInvitationsPausedAsync("a", true));
        Assert.True((await service.InspectAsync("a"))!.InvitationsPaused);
        var second = await service.InspectAsync("b");
        Assert.False(second!.InvitationsPaused);
        Assert.Equal("beta", second.Directory.TenantId);
        Assert.Contains(second.Directory.Members, m => m.Identifier == "beta-user");
        Assert.DoesNotContain(second.Directory.Members, m => m.Identifier == "alpha-user");
        Assert.Equal(20, Assert.Single(second.Usage!.Measurements).Average);
        tokens.DenyBeta = true;
        Assert.Single((await service.ListAsync()).Targets);
        Assert.Null(await service.InspectAsync("b"));
        Assert.False(await service.SetInvitationsPausedAsync("b", true));
        tokens.LocalAccess = false;
        Assert.Empty((await service.ListAsync()).Targets);
        Assert.Null(await service.InspectAsync("a"));
        Assert.False(await service.SetInvitationsPausedAsync("a", false));
    }

    private sealed class ServiceTokens(WebApplication alpha, WebApplication beta)
        : AuthenticationStateProvider, IDelegatedEnvironmentTokenProvider, ICloudShellAuthorizationService
    {
        private readonly AuthenticationState state = new(new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "agent")], "test")));
        internal bool DenyBeta;
        internal bool LocalAccess = true;
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(state);
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) => LocalAccess && permission is
            CloudShellPermissions.Administration.ReadServiceDirectory or CloudShellPermissions.Administration.ManageTenants or
            CloudShellPermissions.Administration.ReadUsage;
        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) => false;
        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => false;
        public ValueTask<string> GetAccessTokenAsync(ClaimsPrincipal caller, ControlPlaneEnvironmentConnection destination, CancellationToken token)
        {
            var second = destination.ConnectionProfile == "b";
            return ValueTask.FromResult(ServiceToken(second ? beta : alpha,
                second && DenyBeta ? "CloudShell.TenantAdministrator" : "CloudShell.ServiceAdministrator"));
        }
    }

    private sealed class Destinations(HttpMessageHandler first, HttpMessageHandler second) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker a = new(first);
        private readonly HttpMessageInvoker b = new(second);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var url = request.RequestUri!;
            Assert.True(url.AbsolutePath.StartsWith("/api/control-plane/v1/administration", StringComparison.Ordinal) ||
                url.AbsolutePath == "/api/control-plane/v1/whoami");
            return (url.Host == "b.example.test" ? b : a).SendAsync(request, token);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { a.Dispose(); b.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
