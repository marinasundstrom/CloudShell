using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using CloudShell.ControlPlane.Providers;

namespace CloudShell.ResourceModel.Tests;

public sealed class DurableProcessRecoveryTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    [Trait("Category", "Integration")]
    public async Task KilledHostIsReplacedWithoutDuplicatingWorkload(string environment)
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "cloudshell-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var hosts = new List<Process>();
        var workloads = new List<Process>();
        try
        {
            var marker = Path.Combine(root, "ready");
            var first = LaunchHost(root, marker, environment);
            hosts.Add(first);
            await Until(() => File.Exists(marker) && File.ReadAllText(marker).Length > 0);
            var pid = int.Parse(await File.ReadAllTextAsync(marker));
            workloads.Add(Process.GetProcessById(pid));
            var contenderMarker = Path.Combine(root, "contender");
            var contender = LaunchHost(root, contenderMarker, environment);
            hosts.Add(contender);
            await contender.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal("blocked", await File.ReadAllTextAsync(contenderMarker));
            Assert.False(workloads[0].HasExited);

            first.Kill(entireProcessTree: false);
            await first.WaitForExitAsync();
            Assert.False(workloads[0].HasExited);
            File.Delete(marker);
            var replacement = LaunchHost(root, marker, environment, restart: true);
            hosts.Add(replacement);
            await Until(() => File.Exists(marker) && File.ReadAllText(marker).Length > 0);
            Assert.Equal(pid, int.Parse(await File.ReadAllTextAsync(marker)));
            await replacement.StandardInput.WriteLineAsync("restart");
            await replacement.StandardInput.FlushAsync();
            await Until(() => int.TryParse(File.ReadAllText(marker), out var next) && next != pid);
            var nextPid = int.Parse(await File.ReadAllTextAsync(marker));
            workloads.Add(Process.GetProcessById(nextPid));
            await Until(() => workloads[0].HasExited);
            await replacement.StandardInput.WriteLineAsync("stop");
            await replacement.StandardInput.FlushAsync();
            await replacement.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(0, replacement.ExitCode);
            Assert.True(workloads[1].HasExited);
            var record = JsonNode.Parse(await File.ReadAllTextAsync(Directory.GetFiles(root, "*.json").Single()))!;
            Assert.Equal("Stopped", record["Phase"]!.GetValue<string>());
            Assert.Empty(record["Processes"]!.AsArray());
        }
        finally
        {
            foreach (var host in hosts) { if (!host.HasExited) { host.Kill(true); await host.WaitForExitAsync(); } host.Dispose(); }
            foreach (var process in workloads) { if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); } process.Dispose(); }
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("identity")]
    [InlineData("machine")]
    [InlineData("corrupt")]
    [InlineData("kind")]
    [InlineData("missing")]
    [Trait("Category", "Integration")]
    public async Task UncertainOwnershipBlocksLaunchAndDoesNotKillUnverifiedProcess(string fault)
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "cloudshell-journal-" + Guid.NewGuid().ToString("N"));
        using var process = Process.Start(new ProcessStartInfo("/bin/sleep", "60") { UseShellExecute = false })!;
        try
        {
            using (var journal = new DurableProcessOwnership(root, "worker", "service-process"))
            {
                journal.Prepare(); journal.Track(process);
                if (fault != "pending") journal.Commit();
            }
            var path = Directory.GetFiles(root, "*.json").Single();
            var value = JsonNode.Parse(File.ReadAllText(path))!;
            if (fault == "identity") value["Processes"]![0]!["StartedUtcTicks"] = 1;
            if (fault == "machine") value["Machine"] = "foreign-machine";
            if (fault == "kind") value["Kind"] = "other-runtime";
            File.WriteAllText(path, fault == "corrupt" ? "{" : value.ToJsonString());
            if (fault == "missing") { process.Kill(); await process.WaitForExitAsync(); }
            var before = File.ReadAllText(path);
            var starts = 0;
            await using (var runtime = new ProcessRuntimeSupervision(new(), new() { OwnershipDirectory = root }))
            {
                ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> Start(CancellationToken _) { starts++; return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>([]); }
                foreach (var operation in new[] { "start", "restart", "stop", "start" })
                    Assert.NotEmpty(await runtime.ExecuteAsync("worker", operation, Start, default));
                Assert.Equal(0, starts);
                Assert.Equal(fault == "missing", process.HasExited);
            }
            Assert.Equal(before, File.ReadAllText(path));
        }
        finally { if (!process.HasExited) { process.Kill(); await process.WaitForExitAsync(); } Directory.Delete(root, true); }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SharedSupervisorAdoptsSurvivorAndRetainsRetryBudget()
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "cloudshell-adopt-" + Guid.NewGuid().ToString("N"));
        using var process = Process.Start(new ProcessStartInfo("/bin/sleep", "60") { UseShellExecute = false })!;
        try
        {
            using (var journal = new DurableProcessOwnership(root, "worker", "service-process"))
            { journal.Prepare(); journal.Track(process); journal.Commit(); journal.SetRestartCount(2); }
            var owned = new ConcurrentDictionary<string, Process>();
            await using (var runtime = new ProcessRuntimeSupervision(owned, new() { OwnershipDirectory = root, MaxAutomaticRestarts = 2 }))
            {
                var starts = 0;
                ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> Start(CancellationToken _) { starts++; return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>([]); }
                Assert.Empty(await runtime.ExecuteAsync("worker", "start", Start, default));
                Assert.Equal(process.Id, owned["worker"].Id);
                process.Kill(); await process.WaitForExitAsync();
                await Until(() => runtime.GetStatus("worker") == ResourceWebAppRuntimeStatus.Failed);
                Assert.Equal(0, starts);
            }
            using var final = new DurableProcessOwnership(root, "worker", "service-process");
            Assert.Empty(final.Reconcile());
        }
        finally { if (!process.HasExited) { process.Kill(); await process.WaitForExitAsync(); } Directory.Delete(root, true); }
    }

    [Fact]
    public async Task InterruptedCallbackCannotOverwritePendingLaunchOnRetry()
    {
        var root = Path.Combine(Path.GetTempPath(), "cloudshell-pending-" + Guid.NewGuid().ToString("N"));
        try
        {
            var starts = 0;
            await using (var runtime = new ProcessRuntimeSupervision(new(), new() { OwnershipDirectory = root }))
            {
                ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> Start(CancellationToken _)
                {
                    starts++;
                    throw new InvalidOperationException("Callback failed before registering its process");
                }
                Assert.NotEmpty(await runtime.ExecuteAsync("worker", "start", Start, default));
                Assert.NotEmpty(await runtime.ExecuteAsync("worker", "start", Start, default));
                Assert.Equal(1, starts);
            }
            using var journal = new DurableProcessOwnership(root, "worker", "service-process");
            Assert.Throws<InvalidOperationException>(() => journal.Reconcile());
            Assert.Throws<InvalidOperationException>(() => journal.Prepare());
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task DurableExecutableRejectsUnrecoverableMountsBeforeLaunching()
    {
        var root = Path.Combine(Path.GetTempPath(), "cloudshell-mounted-" + Guid.NewGuid().ToString("N"));
        try
        {
            var type = new ExecutableApplicationResourceTypeProvider();
            var resource = new ResourceResolver([ExecutableApplicationResourceTypeProvider.ClassDefinition], [type.TypeDefinition],
                capabilityAttributeProviders: [new VolumeConsumerCapabilityProvider()])
                .Resolve(new ResourceState("mounted", type.TypeId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                {
                    [ExecutableApplicationResourceTypeProvider.Attributes.ExecutablePath] = "never-launch",
                    [ResourceAttributeId.Create(VolumeConsumerCapabilityProvider.CapabilityIdValue.ToString())] =
                        ResourceAttributeValue.FromObject(new VolumeConsumerDefinition([new("storage.volume:data", "data", false)]))
                }));
            await using var runtime = new ExecutableApplicationProcessRuntimeController(options:
                Microsoft.Extensions.Options.Options.Create(new ExecutableProcessRuntimeOptions { OwnershipDirectory = root }));
            var diagnostic = Assert.Single(await runtime.StartAsync(resource));
            Assert.EndsWith("durableMountRecoveryUnsupported", diagnostic.Code.ToString());
            Assert.Null(runtime.GetSnapshot(resource.EffectiveResourceId).ProcessId);
        }
        finally { Directory.Delete(root, true); }
    }

    private static Process LaunchHost(string root, string marker, string environment, bool restart = false)
    {
        var configuration = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))!.Name;
        var assembly = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../Fixtures/RecoveryHost/bin", configuration, "net11.0/RecoveryHost.dll"));
        var info = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardInput = true };
        info.ArgumentList.Add(assembly); info.ArgumentList.Add(root); info.ArgumentList.Add(marker);
        if (restart) info.ArgumentList.Add("restart");
        info.Environment["DOTNET_ENVIRONMENT"] = environment;
        return Process.Start(info)!;
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!condition()) await Task.Delay(25, timeout.Token);
    }
}
