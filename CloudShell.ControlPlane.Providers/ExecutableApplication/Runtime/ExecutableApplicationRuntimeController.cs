using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CloudShell.ControlPlane.Providers;

public interface IExecutableApplicationRuntimeController
{
    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StartAsync(
        Resource resource,
        CancellationToken cancellationToken = default);
}

public interface IExecutableApplicationRuntimeMonitor
{
    ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default);
}

public enum ExecutableProcessStatus { Stopped, Starting, Running, Stopping, Failed }

public sealed record ExecutableProcessSnapshot(ExecutableProcessStatus Status, int? ProcessId,
    int? LastExitCode, int RestartCount, DateTimeOffset UpdatedAt);

public sealed class ExecutableProcessRuntimeOptions
{
    public int MaxAutomaticRestarts { get; set; }
    /// <summary>Opt-in absolute persistent directory for same-machine process ownership.</summary>
    public string? OwnershipDirectory { get; set; }
    public TimeSpan RestartDelay { get; set; } = TimeSpan.FromSeconds(2);
    public TimeSpan ShutdownGracePeriod { get; set; } = TimeSpan.FromSeconds(5);
}

public interface IExecutableApplicationLifecycleController : IExecutableApplicationRuntimeController
{
    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StopAsync(Resource resource, CancellationToken cancellationToken = default);
    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> RestartAsync(Resource resource, CancellationToken cancellationToken = default);
    ExecutableProcessSnapshot GetSnapshot(string resourceId);
}

public sealed class ExecutableApplicationProcessRuntimeController :
    IExecutableApplicationLifecycleController, IExecutableApplicationRuntimeMonitor, IDisposable, IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILocalProcessVolumeAttachments? _volumeAttachments;
    private readonly int _maxRestarts;
    private readonly TimeSpan _restartDelay;
    private readonly TimeSpan _shutdownGrace;
    private readonly string? _ownershipDirectory;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _supervision;
    private int _disposed;
    private readonly object _disposeLock = new();
    private Task? _disposeTask;

    public ExecutableApplicationProcessRuntimeController(ILocalProcessVolumeAttachments? volumeAttachments = null,
        Microsoft.Extensions.Options.IOptions<ExecutableProcessRuntimeOptions>? options = null)
    {
        var settings = options?.Value ?? new();
        if (settings.MaxAutomaticRestarts is < 0 or > 100 || settings.RestartDelay < TimeSpan.Zero ||
            settings.RestartDelay > TimeSpan.FromHours(1) || settings.ShutdownGracePeriod < TimeSpan.Zero ||
            settings.ShutdownGracePeriod > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(options), "Invalid executable supervision limits.");
        _ownershipDirectory = settings.OwnershipDirectory;
        _volumeAttachments = volumeAttachments;
        _maxRestarts = settings.MaxAutomaticRestarts;
        _restartDelay = settings.RestartDelay;
        _shutdownGrace = settings.ShutdownGracePeriod;
        _supervision = Task.Run(SuperviseAsync);
    }

    public ExecutableProcessSnapshot GetSnapshot(string resourceId) =>
        _entries.TryGetValue(resourceId, out var entry) ? Volatile.Read(ref entry.Snapshot) :
            new(ExecutableProcessStatus.Stopped, null, null, 0, DateTimeOffset.UtcNow);

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StartAsync(Resource resource, CancellationToken cancellationToken = default) =>
        ExecuteAsync(resource, "start", cancellationToken);
    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StopAsync(Resource resource, CancellationToken cancellationToken = default) =>
        ExecuteAsync(resource, "stop", cancellationToken);
    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> RestartAsync(Resource resource, CancellationToken cancellationToken = default) =>
        ExecuteAsync(resource, "restart", cancellationToken);

    private async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(Resource resource, string operation, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(resource);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var entry = _entries.GetOrAdd(resource.EffectiveResourceId, _ => new());
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            ct.ThrowIfCancellationRequested();
            if (_ownershipDirectory is not null && entry.Ownership is null)
            {
                var lease = new DurableProcessOwnership(_ownershipDirectory, resource.EffectiveResourceId, "executable");
                try
                {
                    var existing = lease.Reconcile();
                    if (existing.Count > 1 || (existing.Count > 0 && FileSystemVolumeMountResolver.GetMounts(resource).Count > 0))
                    {
                        foreach (var item in existing) item.Dispose();
                        throw new InvalidDataException("The persisted workload cannot be adopted by this runtime.");
                    }
                    if (existing.Count == 1)
                    {
                        entry.Process = existing[0];
                        entry.Resource = resource;
                        entry.Adopted = true;
                        entry.DesiredRunning = true;
                    }
                    entry.Ownership = lease;
                    entry.RestartCount = lease.RestartCount;
                    if (entry.Process is not null) Publish(entry, ExecutableProcessStatus.Running);
                }
                catch { lease.Dispose(); throw; }
            }
            if (operation == "start" && entry.Process is { HasExited: false }) return [];
            if (operation != "start")
            {
                // Once accepted, stop owns cleanup even if its caller disconnects.
                await StopCoreAsync(entry).ConfigureAwait(false);
                if (operation == "stop") return [];
            }
            ct.ThrowIfCancellationRequested();
            CleanupExited(entry);
            entry.RestartCount = 0;
            entry.Ownership?.SetRestartCount(0);
            entry.Resource = resource;
            entry.DesiredRunning = true;
            entry.RestartAt = null;
            return await LaunchAsync(entry, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            entry.DesiredRunning = false;
            Publish(entry, ExecutableProcessStatus.Failed);
            return [Error(resource, "lifecycleFailed", "The executable lifecycle operation failed. Check execution-host permissions, persistent ownership records, and competing hosts.")];
        }
        finally { entry.Gate.Release(); }
    }

    private async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> LaunchAsync(Entry entry, CancellationToken ct)
    {
        var resource = entry.Resource!;
        var config = resource.Attributes.GetObject<ExecutableApplicationConfiguration>(ExecutableApplicationResourceTypeProvider.Attributes.Command);
        var executable = FirstNonEmpty(resource.Attributes.GetString(ExecutableApplicationResourceTypeProvider.Attributes.ExecutablePath), config?.Path);
        if (string.IsNullOrWhiteSpace(executable))
        {
            entry.DesiredRunning = false;
            Publish(entry, ExecutableProcessStatus.Failed);
            return [ResourceDefinitionDiagnostic.Error("application.executable.pathRequired", "Executable path is required.", ExecutableApplicationResourceTypeProvider.Attributes.ExecutablePath)];
        }
        if (entry.Ownership is not null && FileSystemVolumeMountResolver.GetMounts(resource).Count > 0)
        {
            entry.DesiredRunning = false;
            Publish(entry, ExecutableProcessStatus.Failed);
            return [Error(resource, "durableMountRecoveryUnsupported",
                "Durable process recovery does not yet support local-process volume attachments.")];
        }
        Publish(entry, ExecutableProcessStatus.Starting);
        var phase = "volumeAttachmentFailed";
        Process? process = null;
        try
        {
            if (FileSystemVolumeMountResolver.GetMounts(resource).Count > 0)
            {
                if (_volumeAttachments is null) throw new InvalidOperationException();
                entry.Attachment = await _volumeAttachments.AttachAsync(resource, config?.WorkingDirectory ?? string.Empty, ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            phase = "processStartFailed";
            entry.Ownership?.Prepare();
            entry.Adopted = false;
            process = new Process { StartInfo = CreateStartInfo(resource, executable, config) };
            // Drain both streams to avoid blocking a chatty workload. Log collection is a separate adapter.
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            if (!process.Start()) throw new InvalidOperationException();
            entry.Process = process;
            entry.Ownership?.Track(process);
            entry.Ownership?.Commit();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            Publish(entry, ExecutableProcessStatus.Running);
            return [];
        }
        catch
        {
            entry.DesiredRunning = false;
            if (process is not null)
            {
                try { if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); } }
                catch (InvalidOperationException) { }
                process.Dispose();
            }
            entry.Process = null;
            entry.Ownership?.Clear();
            entry.Attachment?.Dispose();
            entry.Attachment = null;
            Publish(entry, ct.IsCancellationRequested ? ExecutableProcessStatus.Stopped : ExecutableProcessStatus.Failed);
            ct.ThrowIfCancellationRequested();
            return [Error(resource, phase, phase == "volumeAttachmentFailed"
                ? "Volume attachment failed. Check host attachment support, mount permissions, working directory, and target paths."
                : "The executable process could not start. Check its command and execution-host permissions.")];
        }
    }

    private async Task SuperviseAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            while (await timer.WaitForNextTickAsync(_shutdown.Token).ConfigureAwait(false))
            {
                foreach (var entry in _entries.Values)
                {
                    await entry.Gate.WaitAsync(_shutdown.Token).ConfigureAwait(false);
                    try
                    {
                        if (entry.Process is { HasExited: true })
                        {
                            CleanupExited(entry);
                            if (entry.DesiredRunning && entry.LastExitCode != 0 && entry.RestartCount < _maxRestarts)
                            {
                                entry.RestartAt = DateTimeOffset.UtcNow + _restartDelay;
                                Publish(entry, ExecutableProcessStatus.Starting);
                            }
                            else
                            {
                                entry.DesiredRunning = false;
                                Publish(entry, entry.LastExitCode == 0 ? ExecutableProcessStatus.Stopped : ExecutableProcessStatus.Failed);
                            }
                        }
                        if (entry.DesiredRunning && entry.RestartAt is { } due && due <= DateTimeOffset.UtcNow)
                        {
                            entry.RestartAt = null;
                            entry.RestartCount++;
                            entry.Ownership?.SetRestartCount(entry.RestartCount);
                            await LaunchAsync(entry, _shutdown.Token).ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { throw; }
                    catch
                    {
                        entry.DesiredRunning = false;
                        entry.RestartAt = null;
                        Publish(entry, ExecutableProcessStatus.Failed);
                    }
                    finally { entry.Gate.Release(); }
                }
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
    }

    private async Task StopCoreAsync(Entry entry)
    {
        entry.DesiredRunning = false;
        entry.RestartAt = null;
        Publish(entry, ExecutableProcessStatus.Stopping);
        if (entry.Process is { } process && !process.HasExited)
        {
            if (_shutdownGrace > TimeSpan.Zero)
            {
                if (OperatingSystem.IsWindows()) process.CloseMainWindow();
                else SendSignal(process.Id, 15); // SIGTERM: permit the workload to flush and release resources.
                await Task.WhenAny(process.WaitForExitAsync(), Task.Delay(_shutdownGrace)).ConfigureAwait(false);
            }
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
        CleanupExited(entry);
        Publish(entry, ExecutableProcessStatus.Stopped);
    }

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int SendSignal(int pid, int signal);

    private static void CleanupExited(Entry entry)
    {
        if (entry.Process is { } process)
        {
            if (!process.HasExited) throw new InvalidOperationException("Cannot release a live process.");
            entry.LastExitCode = entry.Adopted ? null : process.ExitCode;
            process.Dispose();
            entry.Process = null;
            entry.Ownership?.Clear();
        }
        entry.Attachment?.Dispose();
        entry.Attachment = null;
    }

    private static void Publish(Entry entry, ExecutableProcessStatus status) =>
        Volatile.Write(ref entry.Snapshot, new(status, entry.Process is { HasExited: false } p ? p.Id : null,
            entry.LastExitCode, entry.RestartCount, DateTimeOffset.UtcNow));

    public async ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(string resourceId, CancellationToken cancellationToken = default)
    {
        if (!_entries.TryGetValue(resourceId, out var entry)) return null;
        await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (entry.Process is not { HasExited: false } process) return null;
            var start = DateTimeOffset.UtcNow;
            var cpu = process.TotalProcessorTime;
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            process.Refresh();
            if (process.HasExited) return null;
            var now = DateTimeOffset.UtcNow;
            return new(process.Id, process.StartTime, now,
                Math.Max(0, (process.TotalProcessorTime - cpu).TotalMilliseconds / ((now - start).TotalMilliseconds * Environment.ProcessorCount) * 100),
                process.TotalProcessorTime, process.WorkingSet64, process.PrivateMemorySize64, process.Threads.Count);
        }
        catch (Exception exception) when (exception is not OperationCanceledException) { return null; }
        finally { entry.Gate.Release(); }
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeLock) return new ValueTask(_disposeTask ??= ShutdownAsync());
    }

    private async Task ShutdownAsync()
    {
        Interlocked.Exchange(ref _disposed, 1);
        _shutdown.Cancel();
        await _supervision.ConfigureAwait(false);
        try
        {
            // Independent resources stop concurrently; one failure does not prevent other cleanup.
            await Task.WhenAll(_entries.Values.Select(async entry =>
            {
                await entry.Gate.WaitAsync().ConfigureAwait(false);
                try { await StopCoreAsync(entry).ConfigureAwait(false); }
                finally { entry.Ownership?.Dispose(); entry.Gate.Release(); }
            })).ConfigureAwait(false);
        }
        finally { _shutdown.Dispose(); }
    }
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private static ResourceDefinitionDiagnostic Error(Resource resource, string code, string message) =>
        ResourceDefinitionDiagnostic.Error("application.executable." + code, message, resource.EffectiveResourceId);
    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private sealed class Entry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public Process? Process;
        public DurableProcessOwnership? Ownership;
        public bool Adopted;
        public IDisposable? Attachment;
        public Resource? Resource;
        public bool DesiredRunning;
        public DateTimeOffset? RestartAt;
        public int RestartCount;
        public int? LastExitCode;
        public ExecutableProcessSnapshot Snapshot = new(ExecutableProcessStatus.Stopped, null, null, 0, DateTimeOffset.UtcNow);
    }
    internal static ProcessStartInfo CreateStartInfo(
        Resource resource,
        string executablePath,
        ExecutableApplicationConfiguration? configuration = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath.Trim(),
            Arguments = configuration?.Arguments?.Trim() ?? string.Empty,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (!string.IsNullOrWhiteSpace(configuration?.WorkingDirectory))
        {
            startInfo.WorkingDirectory = configuration.WorkingDirectory.Trim();
        }

        startInfo.Environment[ExecutableApplicationEnvironmentNames.ResourceId] =
            resource.EffectiveResourceId;
        startInfo.Environment[ExecutableApplicationEnvironmentNames.ResourceName] =
            resource.Name;

        return startInfo;
    }

}

public sealed class NoopExecutableApplicationRuntimeController :
    IExecutableApplicationRuntimeController,
    IExecutableApplicationRuntimeMonitor
{
    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StartAsync(
        Resource resource,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
        [
            ExecutableApplicationRuntimeReadiness.CreateMissingDiagnostic(resource)
        ]);

    public ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResourceProcessMonitoringSnapshot?>(null);
}

internal static class ExecutableApplicationRuntimeReadiness
{
    public const string DiagnosticCode = "application.executable.runtimeControllerMissing";

    public static bool IsMissing(IExecutableApplicationRuntimeController? runtimeController) =>
        runtimeController is null or NoopExecutableApplicationRuntimeController;

    public static string CreateMissingReason(Resource resource) =>
        $"Executable application resource '{resource.EffectiveResourceId}' cannot start because no executable application runtime controller is registered.";

    public static ResourceDefinitionDiagnostic CreateMissingDiagnostic(Resource resource) =>
        ResourceDefinitionDiagnostic.Error(
            DiagnosticCode,
            CreateMissingReason(resource),
            resource.EffectiveResourceId);
}

public static class ExecutableApplicationEnvironmentNames
{
    public const string ResourceId = "CLOUDSHELL_RESOURCE_ID";
    public const string ResourceName = "CLOUDSHELL_RESOURCE_NAME";
}
