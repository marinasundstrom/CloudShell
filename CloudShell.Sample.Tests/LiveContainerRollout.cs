using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.Extensions.DependencyInjection;
using static CloudShell.Sample.Tests.LiveKeycloakIdentitySetupTests;

namespace CloudShell.Sample.Tests;

// The registry, image names, network, replica and HTTP responses are unique to this test.
internal sealed class LiveContainerRollout(bool staged = false) : IAsyncDisposable
{
    internal const string Id = "application.container-app:orders";
    private readonly string prefix = $"cs-rollout-{Guid.NewGuid():N}";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private readonly List<string> images = [];
    private readonly CancellationTokenSource deadline = new(TimeSpan.FromMinutes(8));
    private readonly HttpClient client = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(4) };
    private string registry = null!;
    private int port;
    internal bool Staged => staged;
    private readonly int primary = Random.Shared.Next(20000, 26000);
    private readonly int alternate = Random.Shared.Next(27000, 32000);
    private string Replica => prefix + "-replica-1";
    private CancellationToken Token => deadline.Token;

    internal async Task StartAsync()
    {
        // Docker Desktop pulls from the daemon's loopback, not the client host's forwarded ports.
        registry = $"127.0.0.1:{Random.Shared.Next(40000, 60000)}";
        await Docker(Token, "run", "--rm", "-d", "--name", prefix, "--network", "host",
            "-e", $"REGISTRY_HTTP_ADDR={registry}", "registry:2");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        port = ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    internal void Declare(ControlPlaneResourceGraphBuilder resources, string group)
    {
        var host = resources.AddDockerHost("rollout").WithResourceGroup(group).WithAutoStart(false);
        resources.AddContainerApplication("orders").WithResourceGroup(group).WithAutoStart(false)
            .UseDockerHost(host).WithImage($"{registry}/{prefix}:pending").WithReplicas(staged ? 2 : 1)
            .WithHttpEndpoint(targetPort: 80, port: port, host: "127.0.0.1")
            .WithHttpHealthCheck("/", endpointName: "http");
    }

    internal void Configure(IServiceCollection services) =>
        services.AddLocalDockerContainerApplicationRuntime(options => options.AddApplication(Id, "", runtime =>
        {
            runtime.ContainerNetworkName = prefix;
            runtime.IngressConfigurationDirectory = Path.Combine(root.FullName, "ingress");
            if (staged)
            {
                runtime.ReplicaProbePortStart = primary;
                runtime.AlternateReplicaProbePortStart = alternate;
            }
            runtime.IngressContainerName = prefix + "-ingress";
            runtime.ReplicaContainerNamePrefix = prefix + "-replica-";
            runtime.ReplicaNetworkAliasPrefix = prefix + "-replica-";
        }));

    internal async Task<string> PublishAsync(string version)
    {
        var tag = $"{registry}/{prefix}:{version}";
        var file = Path.Combine(root.FullName, "index.html");
        await File.WriteAllTextAsync(file, $"{prefix}-{version}", Token);
        var source = await Docker(Token, "create", "--name", prefix + "-source", "nginx:alpine");
        try
        {
            await Docker(Token, "cp", file, $"{source.Trim()}:/usr/share/nginx/html/index.html");
            if (staged)
            {
                var templates = Directory.CreateDirectory(Path.Combine(root.FullName, "templates"));
                var config = Path.Combine(templates.FullName, "default.conf.template");
                var reject = version switch
                {
                    "broken" => """set $ordinal "${CLOUDSHELL_REPLICA_ORDINAL}"; if ($ordinal = 2) { return 503; }""",
                    "unroutable" => "if ($http_x_forwarded_proto = http) { return 503; }",
                    _ => ""
                };
                await File.WriteAllTextAsync(config, $$"""
                    server {
                        listen 80;
                        add_header X-Replica $hostname;
                        location / {
                            {{reject}}
                            root /usr/share/nginx/html;
                        }
                    }
                    """, Token);
                await Docker(Token, "cp", templates.FullName, $"{source.Trim()}:/etc/nginx/");
            }
            await Docker(Token, "commit", source.Trim(), tag);
        }
        finally { await Docker(CancellationToken.None, "rm", "-v", source.Trim()); }

        string push;
        try { push = await Docker(Token, "push", tag); }
        finally { await Docker(CancellationToken.None, "image", "rm", tag); }
        var digest = Regex.Match(push, @"digest: (sha256:[a-f0-9]{64})");
        Assert.True(digest.Success, "The registry did not return a manifest digest.");
        var image = $"{registry}/{prefix}@{digest.Groups[1].Value}";
        images.Add(image);
        await AssertColdAsync(image);
        return image;
    }

    internal async Task AssertColdAsync(string image)
    {
        var local = await Docker(Token, "image", "ls", "--digests", "--format", "{{.Repository}}@{{.Digest}}", $"{registry}/{prefix}");
        Assert.DoesNotContain(image, local);
        Assert.False(await ManifestWasPulledAsync(image), "The registry already served this image.");
    }

    private async Task<bool> ManifestWasPulledAsync(string image)
    {
        var logs = await Docker(Token, "logs", prefix);
        var digest = image.Split('@')[1];
        return logs.Split('\n').Any(line =>
            line.Contains($"GET /v2/{prefix}/manifests/{digest} HTTP/", StringComparison.Ordinal) &&
            line.Contains("\" 200 ", StringComparison.Ordinal));
    }

    internal Task<string> ReplicaIdAsync() => Docker(Token, "inspect", "--format", "{{.Id}}", Replica);

    internal async Task AssertServingAsync(string image, string version)
    {
        await WaitForResponseAsync($"http://127.0.0.1:{port}/", $"{prefix}-{version}");
        Assert.True(await ManifestWasPulledAsync(image), "The registry did not serve the expected manifest.");
        if (staged)
        {
            var names = await Docker(Token, "ps", "--filter", $"name={prefix}-replica-", "--format", "{{.Names}}");
            var replicas = names.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, replicas.Length);
            var expected = new HashSet<string>();
            foreach (var name in replicas)
            {
                var actualImage = await Docker(Token, "inspect", "--format", "{{.Config.Image}}", name);
                Assert.Equal(image, actualImage.Trim());
                expected.Add((await Docker(Token, "inspect", "--format", "{{.Config.Hostname}}", name)).Trim());
            }
            Assert.Equal(2, expected.Count);
            var seen = new HashSet<string>();
            for (var i = 0; i < 10; i++)
            {
                using var response = await client.GetAsync($"http://127.0.0.1:{port}/", Token);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal($"{prefix}-{version}", await response.Content.ReadAsStringAsync(Token));
                seen.Add(response.Headers.GetValues("X-Replica").Single());
            }
            Assert.True(expected.SetEquals(seen), "Ingress did not serve both expected replica hostnames.");
            return;
        }
        var actual = await Docker(Token, "inspect", "--format", "{{.State.Running}} {{.Config.Image}}", Replica);
        Assert.Equal($"true {image}", actual.Trim());
    }

    internal async Task AssertRollbackAsync(string previous, Func<string, Task> submit)
    {
        var broken = await PublishAsync("broken");
        var deployment = submit(broken);
        var observedFailure = false;
        try
        {
            while (!deployment.IsCompleted)
            {
                Assert.Equal($"{prefix}-second", await client.GetStringAsync($"http://127.0.0.1:{port}/", Token));
                if (!observedFailure)
                {
                    try
                    {
                        using var response = await client.GetAsync($"http://127.0.0.1:{primary + 1}/", Token);
                        if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                            observedFailure = await client.GetStringAsync($"http://127.0.0.1:{primary}/", Token) == $"{prefix}-broken";
                    }
                    catch (HttpRequestException) { } // The candidate slots are still starting.
                }
                await Task.Delay(300, Token);
            }
        }
        finally { await deployment; }

        Assert.True(observedFailure, "Expected a running candidate with only its second replica failing readiness.");
        Assert.True(await ManifestWasPulledAsync(broken));
        await AssertServingAsync(previous, "second");
    }

    internal async Task AssertRouteRestoredAsync(string previous, Func<string, Task> submit)
    {
        var address = $"http://127.0.0.1:{port}/";
        using var before = await client.GetAsync(address, Token);
        var originalRoute = before.Headers.GetValues("X-CloudShell-Route").Single();
        var unroutable = await PublishAsync("unroutable");
        var deployment = submit(unroutable);
        var sawNewRoute = false;
        try
        {
            while (!deployment.IsCompleted && !sawNewRoute)
            {
                using var response = await client.GetAsync(address, Token);
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    Assert.NotEqual(originalRoute, response.Headers.GetValues("X-CloudShell-Route").Single());
                    sawNewRoute = true;
                }
                await Task.Delay(300, Token);
            }
        }
        finally { await deployment; }

        Assert.True(sawNewRoute, "Expected a new route that failed only when reached through Traefik.");
        Assert.True(await ManifestWasPulledAsync(unroutable));
        using var restored = await client.GetAsync(address, Token);
        Assert.Equal(originalRoute, restored.Headers.GetValues("X-CloudShell-Route").Single());
        await AssertServingAsync(previous, "second");
    }

    private async Task WaitForResponseAsync(string address, string expected)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        while (true)
        {
            try
            {
                if ((await client.GetStringAsync(address, timeout.Token)).Trim() == expected) return;
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!timeout.IsCancellationRequested) { }
            await Task.Delay(300, timeout.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        deadline.Dispose();
        var containers = await Docker(CancellationToken.None, "ps", "-a", "--format", "{{.Names}}");
        foreach (var name in containers.Split('\n').Where(n => n == prefix || n.StartsWith(prefix + "-", StringComparison.Ordinal)))
            await Docker(CancellationToken.None, "rm", "-fv", name);
        var networks = await Docker(CancellationToken.None, "network", "ls", "--format", "{{.Name}}");
        if (networks.Split('\n').Contains(prefix)) await Docker(CancellationToken.None, "network", "rm", prefix);
        var local = await Docker(CancellationToken.None, "image", "ls", "--digests", "--format", "{{.Repository}}@{{.Digest}}", $"{registry}/{prefix}");
        foreach (var image in images.Where(image => local.Split('\n').Contains(image)))
            await Docker(CancellationToken.None, "image", "rm", image);
        root.Delete(true);
    }
}
