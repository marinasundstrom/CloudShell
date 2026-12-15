using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.Providers;

public interface IJavaAppRuntimeController
{
    JavaAppRuntimeStatus GetStatus(Resource resource);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default);
}

public interface IJavaAppRuntimeOutputReader
{
    IReadOnlyList<JavaAppRuntimeOutputEntry> ReadOutput(
        string resourceId,
        int maxEntries = 200,
        DateTimeOffset? before = null);
}

public interface IJavaAppRuntimeMonitor
{
    ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default);
}

public interface IJavaAppRuntimeEnvironmentProvider
{
    ValueTask<IReadOnlyDictionary<string, string>> ResolveAsync(
        Resource resource,
        CancellationToken cancellationToken = default);
}

public sealed record JavaAppRuntimeOutputEntry(
    DateTimeOffset Timestamp,
    string Message,
    string Stream,
    string? Severity = null);

public enum JavaAppRuntimeStatus
{
    Unknown,
    Stopped,
    Running,
    Starting,
    Stopping,
    Failed
}

public sealed class JavaAppProcessRuntimeController(
    IEnumerable<IJavaAppRuntimeEnvironmentProvider>? environmentProviders = null,
    IOptions<ProcessRuntimeSupervisionOptions>? supervisionOptions = null) :
    IJavaAppRuntimeController,
    IApplicationDevelopmentRuntime,
    IJavaAppRuntimeOutputReader,
    IJavaAppRuntimeMonitor,
    IDisposable,
    IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, Process> _processes = new(
        StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, BoundedRuntimeOutputBuffer> _output = new(
        StringComparer.OrdinalIgnoreCase);
    private readonly JavaAppProcessCommandFactory _commands = new();
    private readonly IReadOnlyList<IJavaAppRuntimeEnvironmentProvider> _environmentProviders =
        (environmentProviders ?? []).ToArray();

    private ProcessRuntimeSupervision? _supervision;
    private readonly object _supervisionLock = new();
    private ProcessRuntimeSupervision Supervision
    {
        get { lock (_supervisionLock) return _supervision ??= new(_processes, supervisionOptions?.Value); }
    }

    public JavaAppRuntimeStatus GetStatus(Resource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);

        return (JavaAppRuntimeStatus)Supervision.GetStatus(resource.EffectiveResourceId);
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
            JavaAppResourceTypeProvider.Attributes.ProjectPath);
        if (string.IsNullOrWhiteSpace(projectPath))
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.javaApp.pathRequired",
                    "Java app project path is required.",
                    JavaAppResourceTypeProvider.Attributes.ProjectPath)
            ];
        }

        var artifactPath = resource.Attributes.GetString(
            JavaAppResourceTypeProvider.Attributes.ArtifactPath);
        var mainClass = resource.Attributes.GetString(
            JavaAppResourceTypeProvider.Attributes.MainClass);
        if (string.IsNullOrWhiteSpace(artifactPath) &&
            string.IsNullOrWhiteSpace(mainClass))
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.javaApp.launchTargetRequired",
                    "Java app artifact path or main class is required.",
                    JavaAppResourceTypeProvider.Attributes.ArtifactPath)
            ];
        }

        var fullProjectPath = Path.GetFullPath(projectPath, Directory.GetCurrentDirectory());
        if (!Directory.Exists(fullProjectPath))
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.javaApp.projectDirectoryMissing",
                    $"Java app project directory '{fullProjectPath}' does not exist.",
                    resource.EffectiveResourceId)
            ];
        }

        var output = _output.GetOrAdd(
            resource.EffectiveResourceId,
            _ => new BoundedRuntimeOutputBuffer());
        if (!skipBuild) output.Clear();

        IReadOnlyList<ResourceDefinitionDiagnostic> buildDiagnostics = skipBuild ? [] : await BuildProjectAsync(
            resource,
            fullProjectPath,
            output,
            cancellationToken);
        if (buildDiagnostics.Count > 0)
        {
            return buildDiagnostics;
        }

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
                        "application.javaApp.processStartFailed",
                        $"Java app process for '{resource.EffectiveResourceId}' did not start.",
                        resource.EffectiveResourceId)
                ];
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.javaApp.processStartFailed",
                    $"Java app process for '{resource.EffectiveResourceId}' did not start.",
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

    private async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> BuildProjectAsync(
        Resource resource,
        string fullProjectPath,
        BoundedRuntimeOutputBuffer output,
        CancellationToken cancellationToken)
    {
        var startInfo = _commands.CreateBuildStartInfo(resource, fullProjectPath);
        if (startInfo is null)
        {
            return [];
        }

        using var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };
        process.OutputDataReceived += (_, data) =>
            AppendOutput(output, data.Data, "build", "Information");
        process.ErrorDataReceived += (_, data) =>
            AppendOutput(output, data.Data, "build", "Error");

        try
        {
            if (!process.Start())
            {
                return
                [
                    ResourceDefinitionDiagnostic.Error(
                        "application.javaApp.buildStartFailed",
                        $"Java app build for '{resource.EffectiveResourceId}' did not start.",
                        resource.EffectiveResourceId)
                ];
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.javaApp.buildStartFailed",
                    $"Java app build for '{resource.EffectiveResourceId}' did not start.",
                    resource.EffectiveResourceId)
            ];
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try { await process.WaitForExitAsync(cancellationToken); }
        catch (OperationCanceledException)
        {
            await ProcessRuntimeSupervision.StopProcessAsync(process, TimeSpan.Zero);
            throw;
        }

        if (process.ExitCode != 0)
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.javaApp.buildFailed",
                    $"Java app project '{fullProjectPath}' failed to build before starting '{resource.Name}'.",
                    resource.EffectiveResourceId)
            ];
        }

        return [];
    }

    public IReadOnlyList<JavaAppRuntimeOutputEntry> ReadOutput(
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
            output.Append(new JavaAppRuntimeOutputEntry(
                DateTimeOffset.UtcNow,
                message,
                stream,
                severity));
        }
    }

    private sealed class BoundedRuntimeOutputBuffer(int capacity = 1_000)
    {
        private readonly Lock _lock = new();
        private readonly Queue<JavaAppRuntimeOutputEntry> _entries = new();

        public void Append(JavaAppRuntimeOutputEntry entry)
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

        public IReadOnlyList<JavaAppRuntimeOutputEntry> Read(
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

public sealed class NoopJavaAppRuntimeController :
    IJavaAppRuntimeController,
    IJavaAppRuntimeOutputReader,
    IJavaAppRuntimeMonitor
{
    public JavaAppRuntimeStatus GetStatus(Resource resource) =>
        JavaAppRuntimeStatus.Unknown;

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
        [
            JavaAppRuntimeReadiness.CreateMissingDiagnostic(resource, operationId)
        ]);

    public IReadOnlyList<JavaAppRuntimeOutputEntry> ReadOutput(
        string resourceId,
        int maxEntries = 200,
        DateTimeOffset? before = null) =>
        [];

    public ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResourceProcessMonitoringSnapshot?>(null);
}

internal static class JavaAppRuntimeReadiness
{
    public const string DiagnosticCode = "application.javaApp.runtimeControllerMissing";

    public static bool IsMissing(IJavaAppRuntimeController? runtimeController) =>
        runtimeController is null or NoopJavaAppRuntimeController;

    public static string CreateMissingReason(Resource resource, ResourceOperationId operationId) =>
        $"Java app resource '{resource.EffectiveResourceId}' cannot execute '{operationId}' because no Java app runtime controller is registered.";

    public static ResourceDefinitionDiagnostic CreateMissingDiagnostic(
        Resource resource,
        ResourceOperationId operationId) =>
        ResourceDefinitionDiagnostic.Error(
            DiagnosticCode,
            CreateMissingReason(resource, operationId),
            resource.EffectiveResourceId);
}
