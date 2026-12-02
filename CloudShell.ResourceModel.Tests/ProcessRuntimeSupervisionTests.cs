using System.Collections.Concurrent;
using System.Diagnostics;
using CloudShell.ControlPlane.Providers;

namespace CloudShell.ResourceModel.Tests;

public sealed class ProcessRuntimeSupervisionTests
{
    [Fact]
    public async Task CommandsAreSerialized_AndStopCancelsRecovery()
    {
        if (OperatingSystem.IsWindows()) return;
        var processes = new ConcurrentDictionary<string, Process>();
        await using var supervisor = new ProcessRuntimeSupervision(processes, new()
        {
            MaxAutomaticRestarts = 2, RestartDelay = TimeSpan.FromSeconds(1), ShutdownGracePeriod = TimeSpan.FromMilliseconds(50)
        });
        var starts = 0;
        ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> Start(CancellationToken token)
        {
            Interlocked.Increment(ref starts);
            processes["test"] = Launch("exec sleep 60");
            return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>([]);
        }
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => supervisor.ExecuteAsync("test", "start", Start, default).AsTask()));
        Assert.Equal(1, starts);
        var first = processes["test"].Id;
        await supervisor.ExecuteAsync("test", "restart", Start, default);
        Assert.Equal(2, starts);
        Assert.NotEqual(first, processes["test"].Id);
        processes["test"].Kill();
        await Until(() => supervisor.GetStatus("test") == ResourceWebAppRuntimeStatus.Starting);
        await supervisor.ExecuteAsync("test", "stop", Start, default);
        await Task.Delay(1200);
        Assert.Equal(2, starts);
        Assert.Empty(processes);
    }

    [Theory]
    [InlineData(0, 1, ResourceWebAppRuntimeStatus.Stopped)]
    [InlineData(7, 3, ResourceWebAppRuntimeStatus.Failed)]
    public async Task ExitRecoveryIsBounded(int exitCode, int expectedStarts, ResourceWebAppRuntimeStatus expected)
    {
        if (OperatingSystem.IsWindows()) return;
        var processes = new ConcurrentDictionary<string, Process>();
        await using var supervisor = new ProcessRuntimeSupervision(processes, new() { MaxAutomaticRestarts = 2, RestartDelay = TimeSpan.Zero });
        var starts = 0;
        ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> Start(CancellationToken token)
        {
            starts++;
            processes["test"] = Launch("exit " + exitCode);
            return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>([]);
        }
        await supervisor.ExecuteAsync("test", "start", Start, default);
        await Until(() => supervisor.GetStatus("test") == expected);
        Assert.Equal(expectedStarts, starts);
        await supervisor.ExecuteAsync("test", "start", Start, default);
        await Until(() => supervisor.GetStatus("test") == expected);
        Assert.Equal(expectedStarts * 2, starts);
    }

    [Fact]
    public async Task CancelledStartupCleansOwnedProcess_AndShutdownRejectsStarts()
    {
        if (OperatingSystem.IsWindows()) return;
        var processes = new ConcurrentDictionary<string, Process>();
        await using var supervisor = new ProcessRuntimeSupervision(processes, new() { ShutdownGracePeriod = TimeSpan.FromMilliseconds(50) });
        using var cancellation = new CancellationTokenSource();
        async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> Start(CancellationToken token)
        {
            processes["test"] = Launch("exec sleep 60");
            cancellation.Cancel();
            await Task.Delay(10000, token);
            return [];
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => supervisor.ExecuteAsync("test", "start", Start, cancellation.Token).AsTask());
        Assert.Empty(processes);
        Assert.Equal(ResourceWebAppRuntimeStatus.Stopped, supervisor.GetStatus("test"));
        await supervisor.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => supervisor.ExecuteAsync("test", "start", Start, default).AsTask());
    }

    [Fact]
    public async Task GracefulStopFlushesOutput_AndForcedStopWaitsForExit()
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "cloudshell-stop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var processes = new ConcurrentDictionary<string, Process>();
        await using var supervisor = new ProcessRuntimeSupervision(processes, new() { ShutdownGracePeriod = TimeSpan.FromSeconds(1) });
        try
        {
            ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> Start(CancellationToken token)
            {
                var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = root };
                info.ArgumentList.Add("-c");
                info.ArgumentList.Add("trap 'echo flushed > flushed; exit 0' TERM; echo ready > ready; while :; do sleep 0.1; done");
                processes["test"] = Process.Start(info)!;
                return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>([]);
            }
            await supervisor.ExecuteAsync("test", "start", Start, default);
            await Until(() => File.Exists(Path.Combine(root, "ready")));
            await supervisor.ExecuteAsync("test", "stop", Start, default);
            Assert.True(File.Exists(Path.Combine(root, "flushed")));
            Assert.Empty(processes);

            ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> Stubborn(CancellationToken token)
            {
                processes["test"] = Launch("trap '' TERM; exec sleep 60");
                return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>([]);
            }
            await supervisor.ExecuteAsync("test", "start", Stubborn, default);
            await Task.Delay(100);
            var pid = processes["test"].Id;
            await supervisor.DisposeAsync();
            Assert.Empty(processes);
            Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("JavaScriptApp")]
    [InlineData("PythonApp")]
    [InlineData("GoApp")]
    [InlineData("JavaApp")]
    [InlineData("AspNetCoreProject")]
    public async Task LanguageControllersPreserveLifecycleParity(string kind)
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Path.Combine(Path.GetTempPath(), "cloudshell-supervision-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "app.py"), "# lifecycle fixture");
        var runner = Path.Combine(root, "runner");
        await File.WriteAllTextAsync(runner, "#!/bin/sh\necho started\nexec sleep 60\n");
        File.SetUnixFileMode(runner, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var options = Microsoft.Extensions.Options.Options.Create(new ProcessRuntimeSupervisionOptions { ShutdownGracePeriod = TimeSpan.FromMilliseconds(50) });
        try
        {
            switch (kind)
            {
                case "JavaScriptApp":
                {
                    var type = new JavaScriptAppResourceTypeProvider();
                    var resource = new ResourceResolver([JavaScriptAppResourceTypeProvider.ClassDefinition], [type.TypeDefinition])
                        .Resolve(new ResourceState("worker", type.TypeId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                        {
                            [JavaScriptAppResourceTypeProvider.Attributes.ProjectPath] = root,
                            [JavaScriptAppResourceTypeProvider.Attributes.PackageManager] = runner,
                        }));
                    await using var runtime = new JavaScriptAppProcessRuntimeController(supervisionOptions: options);
                    await Verify(resource, runtime.ExecuteAsync, async () => (await runtime.GetMonitoringSnapshotAsync(resource.EffectiveResourceId))?.ProcessId);
                    Assert.Equal(JavaScriptAppRuntimeStatus.Stopped, runtime.GetStatus(resource));
                    break;
                }
                case "PythonApp":
                {
                    var type = new PythonAppResourceTypeProvider();
                    var resource = new ResourceResolver([PythonAppResourceTypeProvider.ClassDefinition], [type.TypeDefinition])
                        .Resolve(new ResourceState("worker", type.TypeId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                        {
                            [PythonAppResourceTypeProvider.Attributes.ProjectPath] = root,
                            [PythonAppResourceTypeProvider.Attributes.Command] = runner,
                            [PythonAppResourceTypeProvider.Attributes.ScriptPath] = "app.py",
                        }));
                    await using var runtime = new PythonAppProcessRuntimeController(supervisionOptions: options);
                    await Verify(resource, runtime.ExecuteAsync, async () => (await runtime.GetMonitoringSnapshotAsync(resource.EffectiveResourceId))?.ProcessId);
                    Assert.Equal(PythonAppRuntimeStatus.Stopped, runtime.GetStatus(resource));
                    break;
                }
                case "GoApp":
                {
                    var type = new GoAppResourceTypeProvider();
                    var resource = new ResourceResolver([GoAppResourceTypeProvider.ClassDefinition], [type.TypeDefinition])
                        .Resolve(new ResourceState("worker", type.TypeId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                        {
                            [GoAppResourceTypeProvider.Attributes.ProjectPath] = root,
                            [GoAppResourceTypeProvider.Attributes.BinaryPath] = runner,
                        }));
                    await using var runtime = new GoAppProcessRuntimeController(supervisionOptions: options);
                    await Verify(resource, runtime.ExecuteAsync, async () => (await runtime.GetMonitoringSnapshotAsync(resource.EffectiveResourceId))?.ProcessId);
                    Assert.Equal(GoAppRuntimeStatus.Stopped, runtime.GetStatus(resource));
                    break;
                }
                case "JavaApp":
                {
                    var type = new JavaAppResourceTypeProvider();
                    var resource = new ResourceResolver([JavaAppResourceTypeProvider.ClassDefinition], [type.TypeDefinition])
                        .Resolve(new ResourceState("worker", type.TypeId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                        {
                            [JavaAppResourceTypeProvider.Attributes.ProjectPath] = root,
                            [JavaAppResourceTypeProvider.Attributes.Command] = runner,
                            [JavaAppResourceTypeProvider.Attributes.MainClass] = "Main",
                        }));
                    await using var runtime = new JavaAppProcessRuntimeController(supervisionOptions: options);
                    await Verify(resource, runtime.ExecuteAsync, async () => (await runtime.GetMonitoringSnapshotAsync(resource.EffectiveResourceId))?.ProcessId);
                    Assert.Equal(JavaAppRuntimeStatus.Stopped, runtime.GetStatus(resource));
                    break;
                }
                case "AspNetCoreProject":
                {
                    var type = new AspNetCoreProjectResourceTypeProvider();
                    var resource = new ResourceResolver([AspNetCoreProjectResourceTypeProvider.ClassDefinition], [type.TypeDefinition])
                        .Resolve(new ResourceState("worker", type.TypeId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                        {
                            [AspNetCoreProjectResourceTypeProvider.Attributes.ExecutablePath] = runner,
                        }));
                    await using var runtime = new AspNetCoreProjectProcessRuntimeController(supervisionOptions: options);
                    await Verify(resource, runtime.ExecuteAsync, async () => (await runtime.GetMonitoringSnapshotAsync(resource.EffectiveResourceId))?.ProcessId);
                    Assert.Equal(AspNetCoreProjectRuntimeStatus.Stopped, runtime.GetStatus(resource));
                    break;
                }
            }
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task Verify(Resource resource,
        Func<Resource, ResourceOperationId, CancellationToken, ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>>> execute,
        Func<Task<int?>> pid)
    {
        var starts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => execute(resource, "start", default).AsTask()));
        Assert.All(starts, Assert.Empty);
        var first = await pid();
        Assert.NotNull(first);
        Assert.Empty(await execute(resource, "restart", default));
        var second = await pid();
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
        Assert.Empty(await execute(resource, "stop", default));
        Assert.Null(await pid());
    }

    private static Process Launch(string command)
    {
        var info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        info.ArgumentList.Add("-c"); info.ArgumentList.Add(command);
        return Process.Start(info)!;
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(25, timeout.Token);
    }
}
