using System.Diagnostics;
using CloudShell.ControlPlane.Providers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CloudShell.ResourceModel.Tests;

public sealed class ExecutableProcessLifecycleTests
{
    [Fact]
    public async Task ConcurrentStart_IsIdempotent_AndRestartReplacesTheProcess()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var runtime = Runtime();
        var resource = Resource("exec sleep 60");
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => runtime.StartAsync(resource).AsTask()));
        Assert.All(results, Assert.Empty);
        var first = runtime.GetSnapshot(resource.EffectiveResourceId).ProcessId;
        Assert.NotNull(first);
        Assert.Empty(await runtime.RestartAsync(resource));
        var second = runtime.GetSnapshot(resource.EffectiveResourceId).ProcessId;
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
        Assert.False(IsRunning(first!.Value));
        Assert.Empty(await runtime.StopAsync(resource));
        Assert.Empty(await runtime.StopAsync(resource));
        Assert.False(IsRunning(second!.Value));
        Assert.Equal(ExecutableProcessStatus.Stopped, runtime.GetSnapshot(resource.EffectiveResourceId).Status);
    }

    [Theory]
    [InlineData(0, ExecutableProcessStatus.Stopped)]
    [InlineData(7, ExecutableProcessStatus.Failed)]
    public async Task ExitsAreObservedWithoutPollingMetrics(int exitCode, ExecutableProcessStatus expected)
    {
        if (OperatingSystem.IsWindows()) return;
        await using var runtime = Runtime();
        var resource = Resource("exit " + exitCode);
        Assert.Empty(await runtime.StartAsync(resource));
        await Until(() => runtime.GetSnapshot(resource.EffectiveResourceId).Status == expected);
        Assert.Equal(exitCode, runtime.GetSnapshot(resource.EffectiveResourceId).LastExitCode);
        var state = new ExecutableApplicationResourceManagerStateProvider(runtime).GetState(resource);
        Assert.Equal(exitCode == 0 ? CloudShell.Abstractions.ResourceManager.ResourceState.Stopped : CloudShell.Abstractions.ResourceManager.ResourceState.Degraded, state);
    }

    [Fact]
    public async Task CrashRecoveryIsBounded_AndManualStartResetsBudget()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var runtime = Runtime(2);
        var resource = Resource("exit 7");
        Assert.Empty(await runtime.StartAsync(resource));
        await Until(() => runtime.GetSnapshot(resource.EffectiveResourceId).Status == ExecutableProcessStatus.Failed);
        Assert.Equal(2, runtime.GetSnapshot(resource.EffectiveResourceId).RestartCount);
        Assert.Equal(7, runtime.GetSnapshot(resource.EffectiveResourceId).LastExitCode);
        Assert.Empty(await runtime.StartAsync(Resource("exec sleep 60")));
        Assert.Equal(0, runtime.GetSnapshot(resource.EffectiveResourceId).RestartCount);
        await runtime.StopAsync(resource);
    }

    [Fact]
    public async Task StopCancelsPendingAutomaticRecovery()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var runtime = Runtime(2, TimeSpan.FromSeconds(1));
        var resource = Resource("exit 7");
        await runtime.StartAsync(resource);
        await Until(() => runtime.GetSnapshot(resource.EffectiveResourceId) is { Status: ExecutableProcessStatus.Starting, LastExitCode: 7 });
        await runtime.StopAsync(resource);
        await Task.Delay(1200);
        Assert.Equal(ExecutableProcessStatus.Stopped, runtime.GetSnapshot(resource.EffectiveResourceId).Status);
        Assert.Equal(0, runtime.GetSnapshot(resource.EffectiveResourceId).RestartCount);
    }

    [Fact]
    public async Task StopAllowsGracefulExit_AndForcesAnUnresponsiveProcess()
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "cloudshell-shutdown-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await using var runtime = Runtime(grace: TimeSpan.FromSeconds(1));
            var resource = Resource("trap 'printf flushed > flushed; exit 0' TERM; printf ready > ready; while :; do sleep 0.1; done", root);
            await runtime.StartAsync(resource);
            await Until(() => File.Exists(Path.Combine(root, "ready")));
            Assert.Empty(await runtime.StopAsync(resource));
            Assert.Equal("flushed", await File.ReadAllTextAsync(Path.Combine(root, "flushed")));
            var stubborn = Resource("trap '' TERM; sleep 60 & printf $! > child; printf ready > stubborn; wait", root);
            await runtime.StartAsync(stubborn);
            await Until(() => File.Exists(Path.Combine(root, "stubborn")));
            var pid = runtime.GetSnapshot(stubborn.EffectiveResourceId).ProcessId!.Value;
            var childPid = int.Parse(await File.ReadAllTextAsync(Path.Combine(root, "child")));
            var elapsed = Stopwatch.StartNew();
            Assert.Empty(await runtime.StopAsync(stubborn));
            Assert.False(IsRunning(pid));
            await Until(() => !IsRunning(childPid));
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(5));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task HostShutdownStopsOwnedWorkloads_AndDisablesFurtherStarts()
    {
        if (OperatingSystem.IsWindows()) return;
        var services = new ServiceCollection();
        services.AddExecutableApplicationResourceType();
        await using var provider = services.BuildServiceProvider();
        var runtime = Assert.IsType<ExecutableApplicationProcessRuntimeController>(provider.GetRequiredService<IExecutableApplicationRuntimeController>());
        var resource = Resource("exec sleep 60");
        await runtime.StartAsync(resource);
        var pid = runtime.GetSnapshot(resource.EffectiveResourceId).ProcessId!.Value;
        foreach (var hosted in provider.GetServices<IHostedService>()) await hosted.StopAsync(default);
        Assert.False(IsRunning(pid));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await runtime.StartAsync(resource));
    }

    [Fact]
    public async Task CanceledStartDoesNotLaunch_AndFailedLaunchIsObservable()
    {
        await using var runtime = Runtime();
        var resource = Resource("exit 0");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await runtime.StartAsync(resource, new CancellationToken(true)));
        Assert.Null(runtime.GetSnapshot(resource.EffectiveResourceId).ProcessId);
        var type = new ExecutableApplicationResourceTypeProvider();
        var missing = new ResourceResolver([ExecutableApplicationResourceTypeProvider.ClassDefinition], [type.TypeDefinition])
            .Resolve(new ResourceState("missing", type.TypeId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
            { [ExecutableApplicationResourceTypeProvider.Attributes.ExecutablePath] = "/missing-cloudshell-test-executable" }));
        Assert.Contains(await runtime.StartAsync(missing), d => d.Code == "application.executable.processStartFailed");
        Assert.Equal(ExecutableProcessStatus.Failed, runtime.GetSnapshot(missing.EffectiveResourceId).Status);
    }

    [Fact]
    public void TypeAdvertisesStartStopAndRestart()
    {
        var resource = Resource("exit 0");
        Assert.Equal(3, resource.Operations.Count);
    }

    private static ExecutableApplicationProcessRuntimeController Runtime(int retries = 0, TimeSpan? delay = null, TimeSpan? grace = null) =>
        new(options: Options.Create(new ExecutableProcessRuntimeOptions
        { MaxAutomaticRestarts = retries, RestartDelay = delay ?? TimeSpan.FromMilliseconds(50), ShutdownGracePeriod = grace ?? TimeSpan.FromMilliseconds(50) }));
    private static Resource Resource(string command, string? directory = null)
    {
        var type = new ExecutableApplicationResourceTypeProvider();
        return new ResourceResolver([ExecutableApplicationResourceTypeProvider.ClassDefinition], [type.TypeDefinition])
            .Resolve(new ResourceState("worker", type.TypeId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
            {
                [ExecutableApplicationResourceTypeProvider.Attributes.ExecutablePath] = "/bin/sh",
                [ExecutableApplicationResourceTypeProvider.Attributes.Command] = ResourceAttributeValue.FromObject(
                    new ExecutableApplicationConfiguration("/bin/sh", "-c \"" + command + "\"", directory))
            }));
    }
    private static bool IsRunning(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return !process.HasExited; }
        catch (ArgumentException) { return false; }
    }
    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }
}
