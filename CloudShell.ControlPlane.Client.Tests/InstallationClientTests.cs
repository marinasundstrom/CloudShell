using CloudShell.Abstractions.ControlPlane;
using System.Net;
using System.Net.Http.Json;

namespace CloudShell.ControlPlane.Client.Tests;

public sealed class InstallationClientTests
{
    private static readonly Uri Root = new("https://team.example.org/shell");
    private static readonly CloudShellConnectionIdentity Identity = new("work", "acme", "test", new string('A', 64));

    [Fact]
    public async Task VerifiedContextIsPinnedAcrossOperationsAndRediscoveredBeforeReuse()
    {
        using var handler = new DirectoryHandler();
        var client = new CloudShellInstallationClient(Root, new StaticBearerControlPlaneCredential("test-token"), handler);
        var selected = Assert.Single(await client.ListAsync());
        Assert.Equal(Identity, selected.Identity);
        using var connection = await client.ConnectAsync("TEST", selected);
        Assert.Equal(new Uri("https://team.example.org/shell/dev/"), connection.Environment.BaseAddress);
        await connection.ControlPlane.ListResourcesAsync(new());
        Assert.True(handler.Listed);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.ConnectAsync("prod"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.ConnectAsync("unknown"));
        handler.Actor = new string('B', 64);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.ConnectAsync("test", selected));
        handler.Actor = Identity.Actor;
        handler.Revoked = true;
        Assert.Empty(await client.ListAsync());
        await Assert.ThrowsAsync<HttpRequestException>(() => client.ConnectAsync("test", selected));
    }

    [Theory]
    [InlineData("../other")]
    [InlineData("https://evil.example")]
    [InlineData("//evil.example")]
    [InlineData("dev%2F..")]
    [InlineData("dev?x")]
    public async Task UntrustedMountIsRejectedBeforeSendingCredentials(string mount)
    {
        using var handler = new DirectoryHandler { Mount = mount };
        var client = new CloudShellInstallationClient(Root, new StaticBearerControlPlaneCredential("test-token"), handler);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.ListAsync());
        Assert.Equal(1, handler.Requests);
    }

    private sealed class DirectoryHandler : HttpMessageHandler
    {
        public string Mount = "dev";
        public string Actor = Identity.Actor;
        public bool Listed, Revoked;
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Assert.Equal("team.example.org", request.RequestUri!.Host);
            Assert.Equal("Bearer test-token", request.Headers.Authorization?.ToString());
            var path = request.RequestUri.AbsolutePath;
            if (path == "/shell/api/control-plane/v1/installation")
                return Reply(new CloudShellInstallation("work", "acme", Actor, [new("test", Mount), new("prod", "live")]));
            if (Revoked) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            if (path == "/shell/live/api/control-plane/v1/connection")
                return Reply(Identity with { TenantId = "other", EnvironmentId = "prod" });
            Assert.Equal(Identity.ToHeaderValue(), Assert.Single(request.Headers.GetValues(CloudShellConnectionIdentity.Header)));
            if (path == "/shell/dev/api/control-plane/v1/connection") return Reply(Identity);
            Assert.Equal("/shell/dev/api/control-plane/v1/resources", path);
            Listed = true;
            return Reply(Array.Empty<object>());
        }

        private static Task<HttpResponseMessage> Reply<T>(T value) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(value) });
    }
}
