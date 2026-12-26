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
internal sealed class LiveContainerRollout : IAsyncDisposable
{
    internal const string Id = "application.container-app:orders";
    private readonly string prefix = $"cs-rollout-{Guid.NewGuid():N}";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private readonly List<string> images = [];
    private readonly CancellationTokenSource deadline = new(TimeSpan.FromMinutes(8));
    private readonly HttpClient client = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(4) };
    private string registry = null!;
    private int port;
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
            .UseDockerHost(host).WithImage($"{registry}/{prefix}:pending").WithReplicas(1)
            .WithHttpEndpoint(targetPort: 80, port: port, host: "127.0.0.1")
            .WithHttpHealthCheck("/", endpointName: "http");
    }

    internal void Configure(IServiceCollection services) =>
        services.AddLocalDockerContainerApplicationRuntime(options => options.AddApplication(Id, "", runtime =>
        {
            runtime.ContainerNetworkName = prefix;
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
        var actual = await Docker(Token, "inspect", "--format", "{{.State.Running}} {{.Config.Image}}", Replica);
        Assert.Equal($"true {image}", actual.Trim());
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
