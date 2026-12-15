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
    public async Task WaitAsync_DistinguishesDeadlineFromCallerCancellation()
    {
        using var client = new HttpClient(new ProbeHandler(_ => HttpStatusCode.ServiceUnavailable));
        await Assert.ThrowsAsync<TimeoutException>(() => DockerIngressReadiness.WaitAsync(
            client, Endpoint, [new("/health")], TimeSpan.FromMilliseconds(50), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DockerIngressReadiness.WaitAsync(
            client, Endpoint, [new("/health")], TimeSpan.FromSeconds(10), new CancellationToken(true)));
    }

    private sealed class ProbeHandler(Func<HttpRequestMessage, HttpStatusCode> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(respond(request)));
        }
    }
}
