using CloudShell.ControlPlane.Providers;
using System.Net;

namespace CloudShell.ResourceModel.Tests;

public sealed class DockerIngressReadinessTests
{
    private static readonly Uri Endpoint = new("http://127.0.0.1:5092");

    [Fact]
    public void SelectChecks_PrefersStartupAndReadinessForThePublishedEndpoint()
    {
        var health = ResourceHealthCheckDefinition.Http("/health", "http");
        var ready = ResourceHealthCheckDefinition.Http("/ready", "HTTP") with { Type = "readiness" };
        var startup = ResourceHealthCheckDefinition.Http("/startup") with { Type = "startup" };
        ResourceHealthCheckDefinition[] checks =
        [
            health,
            ResourceHealthCheckDefinition.HttpLiveness("/alive"),
            ResourceHealthCheckDefinition.Http("/admin", "admin") with { Type = "readiness" },
            ResourceHealthCheckDefinition.Http("http://example.invalid/health"),
            ResourceHealthCheckDefinition.Http("//example.invalid/health")
        ];

        Assert.Equal("/health", Assert.Single(DockerIngressReadiness.SelectChecks(checks, "http")).Path);
        Assert.Equal(["/ready", "/startup"],
            DockerIngressReadiness.SelectChecks([.. checks, ready, startup], "http").Select(check => check.Path));
        Assert.Empty(DockerIngressReadiness.SelectChecks([ResourceHealthCheckDefinition.HttpLiveness("/alive")], "http"));
    }

    [Fact]
    public async Task WaitAsync_RetriesConnectionAndRoutingFailuresBeforeCompleting()
    {
        var attempts = 0;
        using var client = new HttpClient(new ProbeHandler(request =>
        {
            Assert.Equal(new Uri(Endpoint, "/health"), request.RequestUri);
            return ++attempts switch
            {
                1 => throw new HttpRequestException(),
                2 => HttpStatusCode.NotFound,
                3 => HttpStatusCode.BadGateway,
                _ => HttpStatusCode.OK
            };
        }));

        await DockerIngressReadiness.WaitAsync(client, Endpoint, [new("/health")], TimeSpan.FromSeconds(10), default);
        Assert.Equal(4, attempts);
    }

    [Fact]
    public async Task WaitAsync_RejectsHealthyResponsesFromThePreviousRoute()
    {
        using var client = new HttpClient(new ProbeHandler(_ => HttpStatusCode.OK, "old"));
        await Assert.ThrowsAsync<TimeoutException>(() => DockerIngressReadiness.WaitAsync(
            client, Endpoint, [new("/")], TimeSpan.FromMilliseconds(100), default, "new"));
        await DockerIngressReadiness.WaitAsync(client, Endpoint, [new("/")], TimeSpan.FromSeconds(2), default, "old");
    }

    [Fact]
    public void StagingUsesDisjointSlotsAndRestoresTheOriginalNamesOnTheNextSwitch()
    {
        var definition = new LocalDockerContainerApplicationRuntimeDefinition("orders")
        {
            ReplicaProbePortStart = 9000,
            AlternateReplicaProbePortStart = 9002
        };
        Assert.Throws<InvalidOperationException>(() => definition.ValidateSlots(3, 80));
        Assert.Throws<InvalidOperationException>(() => definition.ValidateSlots(2, 9003));
        definition.ValidateSlots(2, 80);
        var alternate = definition.OtherSlots();
        Assert.Equal(9002, alternate.ReplicaProbePortStart);
        Assert.NotEqual(definition.ReplicaNetworkAliasPrefix, alternate.ReplicaNetworkAliasPrefix);
        Assert.NotEqual(definition.ReplicaContainerNamePrefix, alternate.ReplicaContainerNamePrefix);
        var original = alternate.OtherSlots();
        Assert.Equal(9000, original.ReplicaProbePortStart);
        Assert.Equal(definition.ReplicaContainerNamePrefix, original.ReplicaContainerNamePrefix);
        Assert.Equal(definition.ReplicaNetworkAliasPrefix, original.ReplicaNetworkAliasPrefix);
    }

    [Fact]
    public async Task WaitAsync_DistinguishesDeadlineFromCallerCancellation()
    {
        using var client = new HttpClient(new ProbeHandler(_ => HttpStatusCode.ServiceUnavailable));
        await Assert.ThrowsAsync<TimeoutException>(() => DockerIngressReadiness.WaitAsync(
            client, Endpoint, [new("/health")], TimeSpan.FromMilliseconds(50), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DockerIngressReadiness.WaitAsync(
            client, Endpoint, [new("/health")], TimeSpan.FromSeconds(10), new CancellationToken(true)));
    }

    private sealed class ProbeHandler(Func<HttpRequestMessage, HttpStatusCode> respond, string? marker = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = new HttpResponseMessage(respond(request));
            if (marker is not null) response.Headers.Add("X-CloudShell-Route", marker);
            return Task.FromResult(response);
        }
    }
}
