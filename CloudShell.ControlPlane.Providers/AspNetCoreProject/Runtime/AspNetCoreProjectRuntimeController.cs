using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Options;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Providers;

public interface IAspNetCoreProjectRuntimeController
{
    AspNetCoreProjectRuntimeStatus GetStatus(Resource resource);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default);
}

public interface IAspNetCoreProjectRuntimeOutputReader
{
    IReadOnlyList<AspNetCoreProjectRuntimeOutputEntry> ReadOutput(
        string resourceId,
        int maxEntries = 200,
        DateTimeOffset? before = null);
}

public interface IAspNetCoreProjectRuntimeMonitor
{
    ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default);
}

public interface IAspNetCoreProjectRuntimeEnvironmentProvider
{
    ValueTask<IReadOnlyDictionary<string, string>> ResolveAsync(
        Resource resource,
        CancellationToken cancellationToken = default);
}

public sealed record AspNetCoreProjectRuntimeOutputEntry(
    DateTimeOffset Timestamp,
    string Message,
    string Stream,
    string? Severity = null);

public enum AspNetCoreProjectRuntimeStatus
{
    Unknown,
    Stopped,
    Running,
    Starting,
    Stopping,
    Failed
}

public sealed class AspNetCoreProjectProcessRuntimeController :
    IAspNetCoreProjectRuntimeController,
    IApplicationDevelopmentRuntime,
    IAspNetCoreProjectRuntimeOutputReader,
    IAspNetCoreProjectRuntimeMonitor,
    IDisposable,
    IAsyncDisposable
{
    private readonly IOptions<ProcessRuntimeSupervisionOptions>? _supervisionOptions;
    private static readonly SemaphoreSlim BuildLock = ApplicationDevelopmentBuild.DotNetBuildLock;

    private readonly ConcurrentDictionary<string, Process> _processes = new(
        StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, BoundedRuntimeOutputBuffer> _output = new(
        StringComparer.OrdinalIgnoreCase);
    private readonly AspNetCoreProjectProcessCommandFactory _commands = new();
    private readonly IReadOnlyList<IAspNetCoreProjectRuntimeEnvironmentProvider> _environmentProviders;
    private readonly IApplicationArtifactMaterializer? _artifactMaterializer;
    private readonly IApplicationArtifactFolderResolver _artifactFolderResolver;

    public AspNetCoreProjectProcessRuntimeController(
        ResourceGraphModel? graphModel = null,
        IEnumerable<IAspNetCoreProjectRuntimeEnvironmentProvider>? environmentProviders = null,
        IApplicationArtifactMaterializer? artifactMaterializer = null,
        IApplicationArtifactFolderResolver? artifactFolderResolver = null,
        IOptions<ProcessRuntimeSupervisionOptions>? supervisionOptions = null)
    {
        _supervisionOptions = supervisionOptions;
        var providers = (environmentProviders ?? []).ToList();
        if (graphModel is not null &&
            !providers.OfType<AspNetCoreProjectServiceDiscoveryEnvironmentResolver>().Any())
        {
            providers.Insert(
                0,
                new AspNetCoreProjectServiceDiscoveryEnvironmentResolver(graphModel));
        }

        _environmentProviders = providers;
        _artifactMaterializer = artifactMaterializer;
        _artifactFolderResolver = artifactFolderResolver ?? new ApplicationArtifactFolderResolver();
    }

    private ProcessRuntimeSupervision? _supervision;
    private readonly object _supervisionLock = new();
    private ProcessRuntimeSupervision Supervision
    {
        get { lock (_supervisionLock) return _supervision ??= new(_processes, _supervisionOptions?.Value); }
    }

    public AspNetCoreProjectRuntimeStatus GetStatus(Resource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);

        return (AspNetCoreProjectRuntimeStatus)Supervision.GetStatus(resource.EffectiveResourceId);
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

        if (ApplicationArtifactResourceValidation.UsesUploadedArtifact(resource.Attributes))
        {
            return await StartArtifactAsync(resource, cancellationToken);
        }

        var executablePath = resource.Attributes.GetString(
            AspNetCoreProjectResourceTypeProvider.Attributes.ExecutablePath);
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            return await StartExecutableAsync(resource, executablePath, cancellationToken);
        }

        var projectPath = resource.Attributes.GetString(
            AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath);
        if (string.IsNullOrWhiteSpace(projectPath))
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.aspNetCoreProject.pathRequired",
                    ".NET app path is required.",
                    AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath)
            ];
        }

        var fullProjectPath = Path.GetFullPath(projectPath, Directory.GetCurrentDirectory());
        if (!File.Exists(fullProjectPath))
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.aspNetCoreProject.projectFileMissing",
                    $".NET app file '{fullProjectPath}' does not exist.",
                    resource.EffectiveResourceId)
            ];
        }

        var output = _output.GetOrAdd(
            resource.EffectiveResourceId,
            _ => new BoundedRuntimeOutputBuffer());
        if (!skipBuild) output.Clear();

        if (!skipBuild && !GetBoolean(
                resource,
                AspNetCoreProjectResourceTypeProvider.Attributes.HotReload,
                defaultValue: true))
        {
            var buildDiagnostics = await BuildProjectAsync(
                resource,
                fullProjectPath,
                output,
                cancellationToken);
            if (buildDiagnostics.Count > 0)
            {
                return buildDiagnostics;
            }
        }

        var derivedEnvironmentVariables =
            await ResolveRuntimeEnvironmentVariablesAsync(resource, cancellationToken);
        var startInfo = _commands.CreateStartInfo(
            resource,
            fullProjectPath,
            derivedEnvironmentVariables);

        return StartProcess(resource, startInfo, output);
    }

    private async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StartExecutableAsync(
        Resource resource,
        string executablePath,
        CancellationToken cancellationToken)
    {
        var fullExecutablePath = Path.GetFullPath(executablePath, Directory.GetCurrentDirectory());
        if (!File.Exists(fullExecutablePath))
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.dotnetApp.executableFileMissing",
                    $".NET app executable file '{fullExecutablePath}' does not exist.",
                    AspNetCoreProjectResourceTypeProvider.Attributes.ExecutablePath)
            ];
        }

        var output = _output.GetOrAdd(
            resource.EffectiveResourceId,
            _ => new BoundedRuntimeOutputBuffer());
        output.Clear();

        var derivedEnvironmentVariables =
            await ResolveRuntimeEnvironmentVariablesAsync(resource, cancellationToken);
        var startInfo = _commands.CreateExecutableStartInfo(
            resource,
            fullExecutablePath,
            derivedEnvironmentVariables);

        return StartProcess(resource, startInfo, output);
    }

    private async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StartArtifactAsync(
        Resource resource,
        CancellationToken cancellationToken)
    {
        var artifact = resource.Attributes.GetObject<ApplicationArtifactReference>(
            ApplicationArtifactAttributeIds.Source);
        var artifactFolder = _artifactFolderResolver.GetArtifactFolder(resource);

        if (artifact is not null)
        {
            if (_artifactMaterializer is null)
            {
                return
                [
                    ResourceDefinitionDiagnostic.Error(
                        "application.artifact.materializerUnavailable",
                        "Application artifact source content is not available on this host.",
                        resource.EffectiveResourceId)
                ];
            }

            if (!string.Equals(
                    artifact.ArtifactLayoutKind,
                    "dotnetPublishedOutput",
                    StringComparison.OrdinalIgnoreCase))
            {
                return
                [
                    ResourceDefinitionDiagnostic.Error(
                        "application.aspNetCoreProject.artifactLayoutUnsupported",
                        $"ASP.NET Core artifact layout '{artifact.ArtifactLayoutKind ?? "default"}' cannot be started by the local runtime.",
                        ApplicationArtifactAttributeIds.Source)
                ];
            }

            try
            {
                var materialization = await _artifactMaterializer.MaterializeAsync(
                    resource,
                    artifact,
                    artifactFolder,
                    cancellationToken);
                artifactFolder = materialization.EntryPath;
            }
            catch (Exception exception) when (exception is InvalidDataException or FileNotFoundException or InvalidOperationException)
            {
                return
                [
                    ResourceDefinitionDiagnostic.Error(
                        "application.artifact.materializationFailed",
                        exception.Message,
                        ApplicationArtifactAttributeIds.Source)
                ];
            }
        }

        var applicationAssemblyPath = ResolvePublishedOutputAssembly(
            artifactFolder,
            resource);
        if (applicationAssemblyPath is null)
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.aspNetCoreProject.publishedAssemblyMissing",
                    $"ASP.NET Core resource artifact folder '{artifactFolder}' does not contain a runnable published output assembly.",
                    ResourceAttributeNames.ArtifactsEnabled)
            ];
        }

        var output = _output.GetOrAdd(
            resource.EffectiveResourceId,
            _ => new BoundedRuntimeOutputBuffer());
        output.Clear();

        var derivedEnvironmentVariables =
            await ResolveRuntimeEnvironmentVariablesAsync(resource, cancellationToken);
        var startInfo = _commands.CreatePublishedOutputStartInfo(
            resource,
            applicationAssemblyPath,
            derivedEnvironmentVariables);

        return StartProcess(resource, startInfo, output);
    }

    private IReadOnlyList<ResourceDefinitionDiagnostic> StartProcess(
        Resource resource,
        ProcessStartInfo startInfo,
        BoundedRuntimeOutputBuffer output)
    {
        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };
        process.OutputDataReceived += (_, data) =>
            AppendOutput(output, data.Data, "stdout", "Information");
        var watching = startInfo.ArgumentList.FirstOrDefault() == "watch";
        process.ErrorDataReceived += (_, data) =>
            AppendOutput(output, data.Data, "stderr", GetStandardErrorSeverity(watching, data.Data));

        if (!process.Start())
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    "application.aspNetCoreProject.processStartFailed",
                    $".NET app process for '{resource.EffectiveResourceId}' did not start.",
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

    internal static string GetStandardErrorSeverity(bool watching, string? message)
    {
        // The SDK prints its startup banner and restart shortcut to stderr.
        if (watching && message is not null &&
            (message.StartsWith("dotnet watch 🔥 Hot reload enabled.", StringComparison.Ordinal) ||
             message.StartsWith("dotnet watch 💡 Press Ctrl+R to restart.", StringComparison.Ordinal)))
        {
            return "Information";
        }

        return "Error";
    }

    private static string? ResolvePublishedOutputAssembly(
        string entryPath,
        Resource resource)
    {
        if (File.Exists(entryPath) &&
            string.Equals(Path.GetExtension(entryPath), ".dll", StringComparison.OrdinalIgnoreCase))
        {
            return entryPath;
        }

        if (!Directory.Exists(entryPath))
        {
            return null;
        }

        var runtimeConfigFiles = Directory
            .EnumerateFiles(entryPath, "*.runtimeconfig.json", SearchOption.TopDirectoryOnly)
            .Where(path => !Path.GetFileName(path).Contains("StaticWebAssets", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        foreach (var runtimeConfigFile in runtimeConfigFiles)
        {
            var candidate = Path.Combine(
                entryPath,
                Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(runtimeConfigFile)) + ".dll");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var resourceNamedAssembly = Path.Combine(entryPath, resource.Name + ".dll");
        if (File.Exists(resourceNamedAssembly))
        {
            return resourceNamedAssembly;
        }

        var assemblies = Directory
            .EnumerateFiles(entryPath, "*.dll", SearchOption.TopDirectoryOnly)
            .ToArray();
        return assemblies.Length == 1 ? assemblies[0] : null;
    }

    private static async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> BuildProjectAsync(
        Resource resource,
        string fullProjectPath,
        BoundedRuntimeOutputBuffer output,
        CancellationToken cancellationToken)
    {
        await BuildLock.WaitAsync(cancellationToken);
        try
        {
            var startInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = Path.GetDirectoryName(fullProjectPath) ?? Directory.GetCurrentDirectory(),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("build");
            startInfo.ArgumentList.Add(fullProjectPath);
            startInfo.ArgumentList.Add("--nologo");
            startInfo.ArgumentList.Add("--disable-build-servers");

            using var process = new Process
            {
                StartInfo = startInfo,
                EnableRaisingEvents = true
            };
            process.OutputDataReceived += (_, data) =>
                AppendOutput(output, data.Data, "build", "Information");
            process.ErrorDataReceived += (_, data) =>
                AppendOutput(output, data.Data, "build", "Error");

            if (!process.Start())
            {
                return
                [
                    ResourceDefinitionDiagnostic.Error(
                        "application.aspNetCoreProject.buildStartFailed",
                        $".NET app build for '{resource.EffectiveResourceId}' did not start.",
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
                        "application.aspNetCoreProject.buildFailed",
                        $".NET app '{fullProjectPath}' failed to build before starting '{resource.Name}'.",
                        resource.EffectiveResourceId)
                ];
            }

            return [];
        }
        finally
        {
            BuildLock.Release();
        }
    }

    public IReadOnlyList<AspNetCoreProjectRuntimeOutputEntry> ReadOutput(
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
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                variables[name.Trim()] = value;
            }
        }

        return variables;
    }

    private static bool GetBoolean(
        Resource resource,
        ResourceAttributeId attributeId,
        bool defaultValue) =>
        bool.TryParse(resource.Attributes.GetString(attributeId), out var value)
            ? value
            : defaultValue;

    public ValueTask DisposeAsync() => Supervision.DisposeAsync();

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private static void DisposeProcess(Process process)
    {
        process.Dispose();
    }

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
        if (string.IsNullOrEmpty(message))
        {
            return;
        }

        output.Append(new AspNetCoreProjectRuntimeOutputEntry(
            DateTimeOffset.UtcNow,
            message,
            stream,
            severity));
    }

    private sealed class BoundedRuntimeOutputBuffer(int capacity = 1_000)
    {
        private readonly Lock _lock = new();
        private readonly Queue<AspNetCoreProjectRuntimeOutputEntry> _entries = new();

        public void Append(AspNetCoreProjectRuntimeOutputEntry entry)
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

        public IReadOnlyList<AspNetCoreProjectRuntimeOutputEntry> Read(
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

public sealed class NoopAspNetCoreProjectRuntimeController :
    IAspNetCoreProjectRuntimeController,
    IAspNetCoreProjectRuntimeOutputReader,
    IAspNetCoreProjectRuntimeMonitor
{
    public AspNetCoreProjectRuntimeStatus GetStatus(Resource resource) =>
        AspNetCoreProjectRuntimeStatus.Unknown;

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
        [
            AspNetCoreProjectRuntimeReadiness.CreateMissingDiagnostic(resource, operationId)
        ]);

    public IReadOnlyList<AspNetCoreProjectRuntimeOutputEntry> ReadOutput(
        string resourceId,
        int maxEntries = 200,
        DateTimeOffset? before = null) =>
        [];

    public ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResourceProcessMonitoringSnapshot?>(null);
}

internal static class AspNetCoreProjectRuntimeReadiness
{
    public const string DiagnosticCode = "application.aspNetCoreProject.runtimeControllerMissing";

    public static bool IsMissing(IAspNetCoreProjectRuntimeController? runtimeController) =>
        runtimeController is null or NoopAspNetCoreProjectRuntimeController;

    public static string CreateMissingReason(Resource resource, ResourceOperationId operationId) =>
        $"ASP.NET Core project resource '{resource.EffectiveResourceId}' cannot execute '{operationId}' because no ASP.NET Core project runtime controller is registered.";

    public static ResourceDefinitionDiagnostic CreateMissingDiagnostic(
        Resource resource,
        ResourceOperationId operationId) =>
        ResourceDefinitionDiagnostic.Error(
            DiagnosticCode,
            CreateMissingReason(resource, operationId),
            resource.EffectiveResourceId);
}

public static class AspNetCoreProjectEnvironmentNames
{
    public const string ResourceId = "CLOUDSHELL_RESOURCE_ID";
    public const string ResourceName = "CLOUDSHELL_RESOURCE_NAME";
    public const string DotNetWatchRestartOnRudeEdit = "DOTNET_WATCH_RESTART_ON_RUDE_EDIT";
}
