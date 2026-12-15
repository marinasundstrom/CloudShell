using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CloudShell.ControlPlane.Providers;

/// <summary>Host policy for owned language and backing-service processes. Recovery is opt-in.</summary>
public sealed class ProcessRuntimeSupervisionOptions
{
    public int MaxAutomaticRestarts { get; set; }
    /// <summary>Opt-in absolute persistent directory for same-machine process ownership.</summary>
    public string? OwnershipDirectory { get; set; }
    public TimeSpan RestartDelay { get; set; } = TimeSpan.FromSeconds(2);
    public TimeSpan ShutdownGracePeriod { get; set; } = TimeSpan.FromSeconds(5);
}

internal sealed class ProcessRuntimeSupervision : IAsyncDisposable
{
    private sealed class Entry
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public volatile ResourceWebAppRuntimeStatus Status = ResourceWebAppRuntimeStatus.Stopped;
        public Func<CancellationToken, ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>>>? Start;
        public DateTimeOffset? RetryAt;
        public int Retries;
        public DurableProcessOwnership? Ownership;
        public bool Adopted;
        public Task Observation = Task.CompletedTask;
    }

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Process> _processes;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly int _maximum;
    private readonly TimeSpan _delay;
    private readonly TimeSpan _grace;
    private readonly string? _ownershipDirectory;
    private readonly Task _observer;
    private readonly object _disposeLock = new();
    private Task? _disposeTask;

    public ProcessRuntimeSupervision(ConcurrentDictionary<string, Process> processes, ProcessRuntimeSupervisionOptions? options)
    {
        options ??= new();
        if (options.MaxAutomaticRestarts is < 0 or > 100 ||
            options.RestartDelay < TimeSpan.Zero || options.RestartDelay > TimeSpan.FromHours(1) ||
            options.ShutdownGracePeriod < TimeSpan.Zero || options.ShutdownGracePeriod > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(options));
        _ownershipDirectory = options.OwnershipDirectory;
        _processes = processes;
        _maximum = options.MaxAutomaticRestarts;
        _delay = options.RestartDelay;
        _grace = options.ShutdownGracePeriod;
        _observer = ObserveAsync();
    }

    public ResourceWebAppRuntimeStatus GetStatus(string id) =>
        _entries.TryGetValue(id, out var entry) ? entry.Status : ResourceWebAppRuntimeStatus.Stopped;

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        string id, ResourceOperationId operation,
        Func<CancellationToken, ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>>> start,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_shutdown.IsCancellationRequested, this);
        var entry = _entries.GetOrAdd(id, _ => new());
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        await entry.Gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            if (operation != "start" && operation != "stop" && operation != "restart")
                return await start(linked.Token).ConfigureAwait(false);
            if (_ownershipDirectory is not null && entry.Ownership is null)
            {
                var lease = new DurableProcessOwnership(_ownershipDirectory, id, "service-process");
                try
                {
                    var existing = lease.Reconcile();
                    if (existing.Count > 1) { foreach (var item in existing) item.Dispose(); throw new InvalidDataException(); }
                    if (existing.Count == 1)
                    {
                        _processes[id] = existing[0];
                        entry.Adopted = true;
                        entry.Start = start;
                        entry.Status = ResourceWebAppRuntimeStatus.Running;
                    }
                    entry.Ownership = lease;
                    entry.Retries = lease.RestartCount;
                }
                catch { lease.Dispose(); throw; }
            }
            if (entry.Ownership is { IsPending: true } && !_processes.ContainsKey(id))
                throw new InvalidOperationException("An interrupted launch requires operator reconciliation.");
            if (operation == "start" && _processes.TryGetValue(id, out var running) && !running.HasExited)
                return [];
            entry.Start = null;
            entry.RetryAt = null;
            entry.Retries = 0;
            entry.Ownership?.SetRestartCount(0);
            if (operation == "stop" || operation == "restart")
            {
                entry.Status = ResourceWebAppRuntimeStatus.Stopping;
                await StopAsync(id).ConfigureAwait(false);
                entry.Status = ResourceWebAppRuntimeStatus.Stopped;
                if (operation == "stop") return [];
            }
            // Start may race the observer after an exit; retire the known handle first.
            if (_processes.ContainsKey(id)) await StopAsync(id).ConfigureAwait(false);
            entry.Start = start;
            return await LaunchAsync(id, entry, linked.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            entry.Start = null;
            entry.RetryAt = null;
            entry.Status = ResourceWebAppRuntimeStatus.Failed;
            return [ResourceDefinitionDiagnostic.Error("runtime.processOperationFailed", "The owned process operation did not complete. Verify persistent ownership, competing hosts, and interrupted launch records before retrying.", id)];
        }
        finally { entry.Gate.Release(); }
    }

    private async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> LaunchAsync(string id, Entry entry, CancellationToken token)
    {
        entry.Status = ResourceWebAppRuntimeStatus.Starting;
        try
        {
            token.ThrowIfCancellationRequested();
            entry.Ownership?.Prepare();
            entry.Adopted = false;
            var diagnostics = await entry.Start!(token).ConfigureAwait(false);
            if (diagnostics.Any(d => d.Severity == ResourceDefinitionDiagnosticSeverity.Error))
            {
                await StopAsync(id).ConfigureAwait(false);
                entry.Start = null;
                entry.Status = ResourceWebAppRuntimeStatus.Failed;
            }
            else
            {
                if (entry.Ownership is { } ownership)
                {
                    ownership.Track(_processes[id]);
                    ownership.Commit();
                }
                entry.Status = ResourceWebAppRuntimeStatus.Running;
            }
            return diagnostics;
        }
        catch (OperationCanceledException)
        {
            await StopAsync(id).ConfigureAwait(false);
            entry.Start = null;
            entry.Status = ResourceWebAppRuntimeStatus.Stopped;
            throw;
        }
        catch (Exception)
        {
            await StopAsync(id).ConfigureAwait(false);
            entry.Start = null;
            entry.Status = ResourceWebAppRuntimeStatus.Failed;
            return [ResourceDefinitionDiagnostic.Error("runtime.processStartFailed", "The owned process could not be started.", id)];
        }
    }

    private async Task ObserveAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        try
        {
            while (await timer.WaitForNextTickAsync(_shutdown.Token).ConfigureAwait(false))
            {
                foreach (var (id, entry) in _entries)
                {
                    if (entry.Observation.IsCompleted)
                        entry.Observation = InspectAsync(id, entry);
                }
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
    }

    private async Task InspectAsync(string id, Entry entry)
    {
        if (!await entry.Gate.WaitAsync(0).ConfigureAwait(false)) return;
        try
        {
            if (_processes.TryGetValue(id, out var process) && process.HasExited)
            {
                var failed = entry.Adopted || process.ExitCode != 0;
                _processes.TryRemove(id, out _);
                process.Dispose();
                entry.Ownership?.Clear();
                entry.Status = failed ? ResourceWebAppRuntimeStatus.Failed : ResourceWebAppRuntimeStatus.Stopped;
                if (failed && entry.Start is not null && entry.Retries < _maximum)
                {
                    entry.RetryAt = DateTimeOffset.UtcNow + _delay;
                    entry.Status = ResourceWebAppRuntimeStatus.Starting;
                }
            }
            if (entry.RetryAt is { } retry && retry <= DateTimeOffset.UtcNow)
            {
                entry.RetryAt = null;
                entry.Retries++;
                entry.Ownership?.SetRestartCount(entry.Retries);
                await LaunchAsync(id, entry, _shutdown.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
        catch (Exception)
        {
            // Preserve ownership for a later explicit stop; never retry a failed cleanup.
            entry.Start = null;
            entry.RetryAt = null;
            entry.Status = ResourceWebAppRuntimeStatus.Failed;
        }
        finally { entry.Gate.Release(); }
    }

    private async ValueTask StopAsync(string id)
    {
        if (!_processes.TryGetValue(id, out var process))
        {
            if (_entries.TryGetValue(id, out var empty) && empty.Ownership is { IsPending: false } ownership) ownership.Clear();
            return;
        }
        // On Unix the dotnet watch launcher exits on SIGTERM, orphaning the watcher
        // and application before a subsequent tree kill can reach them.
        var stopWatchTree = !OperatingSystem.IsWindows() &&
            _entries.TryGetValue(id, out var owner) && !owner.Adopted &&
            process.StartInfo.FileName == "dotnet" &&
            process.StartInfo.ArgumentList.FirstOrDefault() == "watch";
        await StopProcessAsync(process, _grace, stopWatchTree).ConfigureAwait(false);
        _processes.TryRemove(id, out _);
        process.Dispose();
        if (_entries.TryGetValue(id, out var entry)) entry.Ownership?.Clear();
    }

    internal static async Task StopProcessAsync(Process process, TimeSpan grace, bool stopWatchTree = false)
    {
        if (process.HasExited) return;
        try
        {
            if (stopWatchTree) process.Kill(entireProcessTree: true);
            else if (OperatingSystem.IsWindows()) process.CloseMainWindow();
            else Kill(process.Id, 15);
            await process.WaitForExitAsync().WaitAsync(grace).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
        catch (InvalidOperationException) when (process.HasExited) { }
    }

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int Kill(int pid, int signal);

    public ValueTask DisposeAsync()
    {
        lock (_disposeLock) return new ValueTask(_disposeTask ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        await _observer.ConfigureAwait(false);
        await Task.WhenAll(_entries.Values.Select(entry => entry.Observation)).ConfigureAwait(false);
        await Task.WhenAll(_entries.Select(async pair =>
        {
            await pair.Value.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                pair.Value.Start = null;
                pair.Value.RetryAt = null;
                await StopAsync(pair.Key).ConfigureAwait(false);
                pair.Value.Status = ResourceWebAppRuntimeStatus.Stopped;
            }
            finally { pair.Value.Ownership?.Dispose(); pair.Value.Gate.Release(); }
        })).ConfigureAwait(false);
    }
}

internal sealed class ProcessRuntimeHostLifetime<T>(T runtime) : Microsoft.Extensions.Hosting.IHostedService
    where T : IAsyncDisposable
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => runtime.DisposeAsync().AsTask();
}
