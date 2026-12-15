using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using CloudShell.ControlPlane.Providers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CloudShell.ResourceModel.Tests;

[Trait("Category", "Integration")]
public sealed class LocalContainerProcessSupervisionTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task ConcurrentStart_Restart_Stop_AndRequestTokenLifetime(string environment)
    {
        if (OperatingSystem.IsWindows()) return;
        await using var fixture = new Fixture(environment: environment);
        using var request = new CancellationTokenSource();
        var starts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition, request.Token).AsTask()));
        Assert.All(starts, Assert.Empty);
        var original = fixture.Pids();
        Assert.Equal(2, original.Length);
        request.Cancel();
        await Task.Delay(250);
        Assert.Equal(ContainerApplicationRuntimeStatus.Running, fixture.Status);
        Assert.Contains(await fixture.Client.GetStringAsync(fixture.Url), original.Select(id => id.ToString()));
        Assert.Empty(await fixture.Bridge.RestartAsync(fixture.Resource, fixture.Definition));
        Assert.All(original, id => Assert.False(IsRunning(id)));
        Assert.DoesNotContain(fixture.Pids()[0], original);
        Assert.Empty(await fixture.Bridge.StopAsync(fixture.Resource));
        Assert.Empty(await fixture.Bridge.StopAsync(fixture.Resource));
        Assert.All(fixture.Pids(), id => Assert.False(IsRunning(id)));
        Assert.Equal(ContainerApplicationRuntimeStatus.Stopped, fixture.Status);
    }

    [Fact]
    public async Task ReplicaExitRecoversWholeUnit_WithBoundedBudget_AndManualReset()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var fixture = new Fixture(1);
        Assert.Empty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
        var first = fixture.Pids();
        Process.GetProcessById(first[0]).Kill();
        await Until(() => fixture.Status == ContainerApplicationRuntimeStatus.Running && !fixture.Pids().Intersect(first).Any());
        Assert.All(first, id => Assert.False(IsRunning(id)));
        Assert.NotEmpty(await fixture.Client.GetStringAsync(fixture.Url));
        Process.GetProcessById(fixture.Pids()[0]).Kill();
        await Until(() => fixture.Status == ContainerApplicationRuntimeStatus.Failed);
        await Until(() => fixture.Pids().All(id => !IsRunning(id)));
        Assert.Empty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
        var reset = fixture.Pids();
        Process.GetProcessById(reset[0]).Kill();
        await Until(() => fixture.Status == ContainerApplicationRuntimeStatus.Running && !fixture.Pids().Intersect(reset).Any());
    }

    [Fact]
    public async Task StopCancelsDelayedRecovery_AndDisposeStopsEverything()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var fixture = new Fixture(2, TimeSpan.FromSeconds(2));
        Assert.Empty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
        Process.GetProcessById(fixture.Pids()[0]).Kill();
        await Until(() => fixture.Status == ContainerApplicationRuntimeStatus.Starting);
        Assert.Empty(await fixture.Bridge.StopAsync(fixture.Resource));
        var stopped = fixture.Pids();
        await Task.Delay(2200);
        Assert.Equal(ContainerApplicationRuntimeStatus.Stopped, fixture.Status);
        Assert.Equal(stopped, fixture.Pids());
        Assert.Empty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
        await Task.WhenAll(fixture.Bridge.DisposeAsync().AsTask(), fixture.Bridge.DisposeAsync().AsTask());
        Assert.All(fixture.Pids(), id => Assert.False(IsRunning(id)));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition).AsTask());
    }

    [Fact]
    public async Task ReadinessTimeout_AndProxyBindFailure_CleanPartialStartup()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var fixture = new Fixture();
        fixture.Definition.Environment["HANG_HEALTH"] = "1";
        fixture.Definition.ReplicaStartTimeout = TimeSpan.FromMilliseconds(500);
        var stopwatch = Stopwatch.StartNew();
        Assert.NotEmpty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Equal(ContainerApplicationRuntimeStatus.Failed, fixture.Status);
        Assert.All(fixture.Pids(), id => Assert.False(IsRunning(id)));
        fixture.Definition.Environment.Remove("HANG_HEALTH");
        fixture.Definition.ReplicaStartTimeout = TimeSpan.FromSeconds(10);
        using var listener = new TcpListener(IPAddress.Loopback, fixture.Definition.IngressPort!.Value);
        listener.Start();
        Assert.NotEmpty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
        Assert.Equal(ContainerApplicationRuntimeStatus.Failed, fixture.Status);
        Assert.All(fixture.Pids(), id => Assert.False(IsRunning(id)));
        listener.Stop();
        Assert.Empty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnexpectedProxyShutdownRecoversTheUnit(bool faulted)
    {
        if (OperatingSystem.IsWindows()) return;
        await using var fixture = new Fixture(1);
        Assert.Empty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
        var original = fixture.Pids();
        var field = typeof(LocalContainerApplicationProcessRuntimeBridge).GetField("states", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var states = (System.Collections.IDictionary)field.GetValue(fixture.Bridge)!;
        var state = states[fixture.Resource.EffectiveResourceId]!;
        var proxy = (Microsoft.AspNetCore.Builder.WebApplication)state.GetType().GetProperty("Proxy")!.GetValue(state)!;
        if (faulted) state.GetType().GetProperty("ProxyTask")!.SetValue(state, Task.FromException(new IOException("Fixture proxy failure")));
        else await proxy.StopAsync();
        await Until(() => fixture.Status == ContainerApplicationRuntimeStatus.Running && !fixture.Pids().Intersect(original).Any());
        Assert.NotEmpty(await fixture.Client.GetStringAsync(fixture.Url));
        Assert.All(original, id => Assert.False(IsRunning(id)));
    }

    [Fact]
    public async Task CancelledReadinessAndHostShutdownCleanUpPartialStart()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var fixture = new Fixture();
        fixture.Definition.Environment["HANG_HEALTH"] = "1";
        using var cancellation = new CancellationTokenSource();
        var start = fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition, cancellation.Token).AsTask();
        await Until(() => fixture.Pids().Length == 2);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
        Assert.Equal(ContainerApplicationRuntimeStatus.Stopped, fixture.Status);
        Assert.All(fixture.Pids(), id => Assert.False(IsRunning(id)));
        var second = fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition).AsTask();
        await Until(() => fixture.Status == ContainerApplicationRuntimeStatus.Starting);
        await fixture.Bridge.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        Assert.All(fixture.Pids(), id => Assert.False(IsRunning(id)));
    }

    [Fact]
    public async Task SlowStartupDoesNotBlockAnotherResource()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var slow = new Fixture();
        await using var fast = new Fixture();
        slow.Definition.Environment["HANG_HEALTH"] = "1";
        using var cancellation = new CancellationTokenSource();
        var pending = slow.Bridge.StartAsync(slow.Resource, slow.Definition, cancellation.Token).AsTask();
        await Until(() => slow.Pids().Length == 2);
        try
        {
            Assert.Empty(await slow.Bridge.StartAsync(fast.Resource, fast.Definition).AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(ContainerApplicationRuntimeStatus.Running, slow.Bridge.GetStatus(fast.Resource.EffectiveResourceId));
            Assert.NotEmpty(await fast.Client.GetStringAsync(fast.Url));
        }
        finally
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            await slow.Bridge.StopAsync(fast.Resource);
        }
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    [Trait("Category", "Integration")]
    public async Task VerifiedReplicaSetIsAdoptedAndProxyIsRecreated(string environment)
    {
        if (OperatingSystem.IsWindows()) return;
        await using var fixture = new Fixture(environment: environment, durable: true);
        var survivors = new List<Process>();
        try
        {
            using (var journal = new DurableProcessOwnership(fixture.JournalDirectory, fixture.Resource.EffectiveResourceId, "replica-unit"))
            {
                journal.Prepare($"2:{fixture.Definition.IngressPort}:{fixture.Definition.ReplicaPortStart}");
                for (var ordinal = 1; ordinal <= 2; ordinal++)
                {
                    var info = new ProcessStartInfo(fixture.Definition.DotNetExecutable) { UseShellExecute = false };
                    info.Environment["ASPNETCORE_URLS"] = $"http://localhost:{fixture.Definition.ReplicaPortStart + ordinal - 1}";
                    info.Environment["CLOUDSHELL_REPLICA_ORDINAL"] = ordinal.ToString();
                    info.Environment["FIXTURE_ROOT"] = fixture.Definition.WorkingDirectory;
                    var process = Process.Start(info)!;
                    survivors.Add(process);
                    journal.Track(process);
                }
                journal.Commit();
            }
            var timeout = fixture.Definition.ReplicaStartTimeout;
            fixture.Definition.ReplicaStartTimeout = TimeSpan.Zero;
            Assert.NotEmpty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
            Assert.All(survivors, process => Assert.False(process.HasExited));
            fixture.Definition.ReplicaStartTimeout = timeout;
            Assert.Empty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
            Assert.Equal(survivors.Select(p => p.Id).Order(), fixture.Pids().Order());
            var response = int.Parse(await fixture.Client.GetStringAsync(fixture.Url));
            Assert.Contains(response, survivors.Select(p => p.Id));
            Assert.Empty(await fixture.Bridge.StartAsync(fixture.Resource, fixture.Definition));
            Assert.Equal(survivors.Select(p => p.Id).Order(), fixture.Pids().Order());
            Assert.Empty(await fixture.Bridge.StopAsync(fixture.Resource));
            Assert.All(survivors, process => Assert.True(process.HasExited));
        }
        finally
        {
            foreach (var process in survivors)
            {
                if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); }
                process.Dispose();
            }
        }
    }

    private static bool IsRunning(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return !process.HasExited; }
        catch (ArgumentException) { return false; }
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!condition()) await Task.Delay(50, timeout.Token);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "cloudshell-replicas-" + Guid.NewGuid().ToString("N"));
        public LocalContainerApplicationProcessRuntimeBridge Bridge { get; }
        public LocalContainerApplicationProcessDefinition Definition { get; }
        public Resource Resource { get; }
        public HttpClient Client { get; } = new() { Timeout = TimeSpan.FromSeconds(5) };
        public string Url => "http://127.0.0.1:" + Definition.IngressPort;
        public ContainerApplicationRuntimeStatus Status => Bridge.GetStatus(Resource.EffectiveResourceId);

        public string JournalDirectory => Path.Combine(root, "ownership");

        public Fixture(int retries = 0, TimeSpan? delay = null, string environment = "Development", bool durable = false)
        {
            Directory.CreateDirectory(root);
            var script = Path.Combine(root, "replica.py");
            File.WriteAllText(script, """
#!/usr/bin/python3
import os, http.server, urllib.parse, time
port = urllib.parse.urlparse(os.environ['ASPNETCORE_URLS']).port
ordinal = os.environ['CLOUDSHELL_REPLICA_ORDINAL']
with open(os.path.join(os.environ['FIXTURE_ROOT'], ordinal + '.pid'), 'w') as f:
    f.write(str(os.getpid()))
class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path == '/health' and os.environ.get('HANG_HEALTH'): time.sleep(20)
        self.send_response(200)
        self.end_headers()
        self.wfile.write(str(os.getpid()).encode())
    def log_message(self, *args): pass
http.server.ThreadingHTTPServer(('127.0.0.1', port), Handler).serve_forever()
""");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var port = Ports();
            Definition = new() { DotNetExecutable = script, ProjectPath = "fixture.csproj", WorkingDirectory = root,
                IngressPort = port, ReplicaPortStart = port + 1, ReplicaStartTimeout = TimeSpan.FromSeconds(10) };
            Definition.Environment["FIXTURE_ROOT"] = root;
            var type = new ContainerApplicationResourceTypeProvider();
            Resource = new ResourceResolver([ContainerApplicationResourceTypeProvider.ClassDefinition], [type.TypeDefinition])
                .Resolve(new ResourceState("replica-test-" + Guid.NewGuid().ToString("N"), type.TypeId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                { [ContainerApplicationResourceTypeProvider.Attributes.ContainerReplicas] = "2" }));
            Bridge = new(new Environment(root) { EnvironmentName = environment }, new ConfigurationManager(), NullLogger<LocalContainerApplicationProcessRuntimeBridge>.Instance,
                Options.Create(new ProcessRuntimeSupervisionOptions { MaxAutomaticRestarts = retries, OwnershipDirectory = durable ? JournalDirectory : null,
                    RestartDelay = delay ?? TimeSpan.FromMilliseconds(100), ShutdownGracePeriod = TimeSpan.FromMilliseconds(100) }));
        }
        public int[] Pids() => Directory.GetFiles(root, "*.pid").Order().Select(File.ReadAllText)
            .Where(s => int.TryParse(s, out _)).Select(int.Parse).ToArray();
        public async ValueTask DisposeAsync()
        {
            await Bridge.DisposeAsync();
            Client.Dispose();
            Directory.Delete(root, true);
        }
        private static readonly object PortLock = new();
        private static readonly HashSet<int> AllocatedPorts = [];

        private static int Ports()
        {
            lock (PortLock) return ReservePorts();
        }

        private static int ReservePorts()
        {
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var listeners = new List<TcpListener>();
                try
                {
                    var first = new TcpListener(IPAddress.Loopback, 0); first.Start(); listeners.Add(first);
                    var port = ((IPEndPoint)first.LocalEndpoint).Port;
                    if (port > 65533 || Enumerable.Range(port, 3).Any(AllocatedPorts.Contains)) continue;
                    for (var n = 1; n <= 2; n++) { var next = new TcpListener(IPAddress.Loopback, port + n); listeners.Add(next); next.Start(); }
                    foreach (var allocated in Enumerable.Range(port, 3)) AllocatedPorts.Add(allocated);
                    return port;
                }
                catch (SocketException) { }
                finally { foreach (var listener in listeners) listener.Stop(); }
            }
            throw new InvalidOperationException("Could not reserve fixture ports.");
        }
    }

    private sealed class Environment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "CloudShell.ReplicaTests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
