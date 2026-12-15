using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.Providers;

public interface IPythonAppRuntimeController
{
    PythonAppRuntimeStatus GetStatus(Resource resource);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default);
}

public interface IPythonAppRuntimeOutputReader
{
    IReadOnlyList<PythonAppRuntimeOutputEntry> ReadOutput(
        string resourceId,
        int maxEntries = 200,
        DateTimeOffset? before = null);
}

public interface IPythonAppRuntimeMonitor
{
    ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default);
}

public interface IPythonAppRuntimeEnvironmentProvider
{
    ValueTask<IReadOnlyDictionary<string, string>> ResolveAsync(
        Resource resource,
        CancellationToken cancellationToken = default);
}

public sealed record PythonAppRuntimeOutputEntry(
    DateTimeOffset Timestamp,
    string Message,
    string Stream,
    string? Severity = null);

public enum PythonAppRuntimeStatus
{
    Unknown,
    Stopped,
    Running,
    Starting,
    Stopping,
    Failed
}

public sealed class PythonAppProcessRuntimeController(
    IEnumerable<IPythonAppRuntimeEnvironmentProvider>? environmentProviders = null,
    IOptions<ProcessRuntimeSupervisionOptions>? supervisionOptions = null) :
    IPythonAppRuntimeController,
    IApplicationDevelopmentRuntime,
    IPythonAppRuntimeOutputReader,
    IPythonAppRuntimeMonitor,
    IDisposable,
    IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Process> _processes = new(
        StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, BoundedRuntimeOutputBuffer> _output = new(
        StringComparer.OrdinalIgnoreCase);
    private readonly PythonAppProcessCommandFactory _commands = new();
    private readonly IReadOnlyList<IPythonAppRuntimeEnvironmentProvider> _environmentProviders =
        (environmentProviders ?? []).ToArray();

    private ProcessRuntimeSupervision? _supervision;
    private readonly object _supervisionLock = new();
    private ProcessRuntimeSupervision Supervision
    {
        get { lock (_supervisionLock) return _supervision ??= new(_processes, supervisionOptions?.Value); }
    }

    public PythonAppRuntimeStatus GetStatus(Resource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);

        return (PythonAppRuntimeStatus)Supervision.GetStatus(resource.EffectiveResourceId);
    }

    public async ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);

        try
        {
            if (!_processes.TryGetValue(resourceId, out var process) || process.HasExited) return null;
            var firstTimestamp = DateTimeOffset.UtcNow;
            var firstProcessorTime = process.TotalProcessorTime;
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);

            process.Refresh();
            if (process.HasExited)
            {
                return null;
            }

            var timestamp = DateTimeOffset.UtcNow;
            var processorTime = process.TotalProcessorTime;
            var elapsed = timestamp - firstTimestamp;
            var cpuPercent = elapsed.TotalMilliseconds > 0
                ? (processorTime - firstProcessorTime).TotalMilliseconds /
                    (elapsed.TotalMilliseconds * Environment.ProcessorCount) * 100
                : 0;

            return new ResourceProcessMonitoringSnapshot(
                process.Id,
                TryGetStartTime(process),
                timestamp,
                Math.Max(0, cpuPercent),
                processorTime,
                process.WorkingSet64,
                process.PrivateMemorySize64,
                process.Threads.Count);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    public bool CanBuild(Resource resource) => ApplicationDevelopmentBuild.CanBuild(resource);

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> RebuildAsync(Resource resource, bool restart, CancellationToken cancellationToken)
    {
        var built = false;
        return Supervision.ExecuteAsync(resource.EffectiveResourceId, restart ? "restart" : "rebuild", async token =>
        {
            if (!built)
            {
                var output = _output.GetOrAdd(resource.EffectiveResourceId, _ => new BoundedRuntimeOutputBuffer());
                var diagnostics = await ApplicationDevelopmentBuild.BuildAsync(resource,
                    (line, severity) => AppendOutput(output, line, "build", severity), token);
                if (!restart || diagnostics.Any(d => d.Severity == ResourceDefinitionDiagnosticSeverity.Error)) return diagnostics;
                built = true;
            }
            return await StartAsync(resource, token, skipBuild: true);
        }, cancellationToken);
    }

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource, ResourceOperationId operationId, CancellationToken cancellationToken = default) =>
        Supervision.ExecuteAsync(resource.EffectiveResourceId, operationId,
            token => operationId == "start" || operationId == "restart" || operationId == "stop"
                ? StartAsync(resource, token)
                : ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
                    [ResourceDefinitionDiagnostic.Error("runtime.operationUnsupported", "Unsupported process operation.", resource.EffectiveResourceId)]),
            cancellationToken);

    private async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StartAsync(
        Resource resource,
        CancellationToken cancellationToken,
        bool skipBuild = false)
    {
        if (_processes.TryGetValue(resource.EffectiveResourceId, out var current) &&
            !current.HasExited)
        {
            return [];
        }

        var projectPath = resource.Attributes.GetString(
            PythonAppResourceTypeProvider.Attributes.ProjectPath);
        if (string.IsNullOrWhiteSpace(projectPath))
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.pythonApp.pathRequired",
                    "Python app project path is required.",
                    PythonAppResourceTypeProvider.Attributes.ProjectPath)
            ];
        }

        var fullProjectPath = Path.GetFullPath(projectPath, Directory.GetCurrentDirectory());
        if (!Directory.Exists(fullProjectPath))
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.pythonApp.projectDirectoryMissing",
                    $"Python app project directory '{fullProjectPath}' does not exist.",
                    resource.EffectiveResourceId)
            ];
        }

        var module = resource.Attributes.GetString(
            PythonAppResourceTypeProvider.Attributes.Module);
        var scriptPath = resource.Attributes.GetString(
            PythonAppResourceTypeProvider.Attributes.ScriptPath);
        if (string.IsNullOrWhiteSpace(module))
        {
            scriptPath = string.IsNullOrWhiteSpace(scriptPath)
                ? "app.py"
                : scriptPath.Trim();
            var effectiveScriptPath = Path.IsPathRooted(scriptPath)
                ? scriptPath
                : Path.GetFullPath(scriptPath, fullProjectPath);
            if (!File.Exists(effectiveScriptPath))
            {
                return
                [
                    ResourceDefinitionDiagnostic.Error(
                        "application.pythonApp.scriptMissing",
                        $"Python app script '{effectiveScriptPath}' does not exist.",
                        PythonAppResourceTypeProvider.Attributes.ScriptPath)
                ];
            }
        }

        var output = _output.GetOrAdd(
            resource.EffectiveResourceId,
            _ => new BoundedRuntimeOutputBuffer());
        if (!skipBuild) output.Clear();

        var derivedEnvironmentVariables =
            await ResolveRuntimeEnvironmentVariablesAsync(resource, cancellationToken);
        var startInfo = _commands.CreateStartInfo(
            resource,
            fullProjectPath,
            derivedEnvironmentVariables);
        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };
        process.OutputDataReceived += (_, data) =>
            AppendOutput(output, data.Data, "stdout", "Information");
        process.ErrorDataReceived += (_, data) =>
            AppendOutput(output, data.Data, "stderr", "Error");

        try
        {
            if (!process.Start())
            {
                return
                [
                    ResourceDefinitionDiagnostic.Error(
                        "application.pythonApp.processStartFailed",
                        $"Python app process for '{resource.EffectiveResourceId}' did not start.",
                        resource.EffectiveResourceId)
                ];
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.pythonApp.processStartFailed",
                    $"Python app process for '{resource.EffectiveResourceId}' did not start.",
                    resource.EffectiveResourceId)
            ];
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _processes.AddOrUpdate(
            resource.EffectiveResourceId,
            process,
            (_, previous) =>
            {
                DisposeProcess(previous);
                return process;
            });

        return [];
    }

    public IReadOnlyList<PythonAppRuntimeOutputEntry> ReadOutput(
        string resourceId,
        int maxEntries = 200,
        DateTimeOffset? before = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);

        return _output.TryGetValue(resourceId, out var output)
            ? output.Read(maxEntries, before)
            : [];
    }

    private async ValueTask<IReadOnlyDictionary<string, string>> ResolveRuntimeEnvironmentVariablesAsync(
        Resource resource,
        CancellationToken cancellationToken)
    {
        if (_environmentProviders.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var provider in _environmentProviders)
        {
            var resolved = await provider.ResolveAsync(resource, cancellationToken);
            foreach (var (name, value) in resolved)
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    variables[name.Trim()] = value;
                }
            }
        }

        return variables;
    }

    public ValueTask DisposeAsync() => Supervision.DisposeAsync();

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private static void DisposeProcess(Process process) =>
        process.Dispose();

    private static DateTimeOffset? TryGetStartTime(Process process)
    {
        try
        {
            return process.StartTime.ToUniversalTime();
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static void AppendOutput(
        BoundedRuntimeOutputBuffer output,
        string? message,
        string stream,
        string severity)
    {
        if (!string.IsNullOrEmpty(message))
        {
            output.Append(new PythonAppRuntimeOutputEntry(
                DateTimeOffset.UtcNow,
                message,
                stream,
                severity));
        }
    }

    private sealed class BoundedRuntimeOutputBuffer(int capacity = 1_000)
    {
        private readonly Lock _lock = new();
        private readonly Queue<PythonAppRuntimeOutputEntry> _entries = new();

        public void Append(PythonAppRuntimeOutputEntry entry)
        {
            lock (_lock)
            {
                _entries.Enqueue(entry);
                while (_entries.Count > capacity)
                {
                    _entries.Dequeue();
                }
            }
        }

        public IReadOnlyList<PythonAppRuntimeOutputEntry> Read(
            int maxEntries,
            DateTimeOffset? before)
        {
            if (maxEntries <= 0)
            {
                return [];
            }

            lock (_lock)
            {
                return _entries
                    .Where(entry => before is null || entry.Timestamp < before)
                    .TakeLast(maxEntries)
                    .ToArray();
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _entries.Clear();
            }
        }
    }
}

public sealed class NoopPythonAppRuntimeController :
    IPythonAppRuntimeController,
    IPythonAppRuntimeOutputReader,
    IPythonAppRuntimeMonitor
{
    public PythonAppRuntimeStatus GetStatus(Resource resource) =>
        PythonAppRuntimeStatus.Unknown;

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
        [
            PythonAppRuntimeReadiness.CreateMissingDiagnostic(resource, operationId)
        ]);

    public IReadOnlyList<PythonAppRuntimeOutputEntry> ReadOutput(
        string resourceId,
        int maxEntries = 200,
        DateTimeOffset? before = null) =>
        [];

    public ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResourceProcessMonitoringSnapshot?>(null);
}

internal static class PythonAppRuntimeReadiness
{
    public const string DiagnosticCode = "application.pythonApp.runtimeControllerMissing";

    public static bool IsMissing(IPythonAppRuntimeController? runtimeController) =>
        runtimeController is null or NoopPythonAppRuntimeController;

    public static string CreateMissingReason(Resource resource, ResourceOperationId operationId) =>
        $"Python app resource '{resource.EffectiveResourceId}' cannot execute '{operationId}' because no Python app runtime controller is registered.";

    public static ResourceDefinitionDiagnostic CreateMissingDiagnostic(
        Resource resource,
        ResourceOperationId operationId) =>
        ResourceDefinitionDiagnostic.Error(
            DiagnosticCode,
            CreateMissingReason(resource, operationId),
            resource.EffectiveResourceId);
}
