using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace CloudShell.ControlPlane.Providers;

public enum ResourceWebAppRuntimeStatus
{
    Unknown,
    Stopped,
    Running,
    Starting,
    Stopping,
    Failed
}

internal sealed record ResourceWebAppProcessOptions(
    string ServiceProjectPath,
    string DefinitionsEnvironmentVariable,
    string ResourceIdEnvironmentVariable,
    string DefinitionsFileName,
    TimeSpan StartupTimeout)
{
    public string? ServiceWorkingDirectory { get; init; }

    public string DefinitionsDirectory { get; init; } = Path.Combine(
        Path.GetTempPath(),
        "CloudShell.ResourceModel",
        "Runtime");

    public IReadOnlyDictionary<string, string> EnvironmentVariables { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

internal sealed class ResourceWebAppProcessRuntime(ProcessRuntimeSupervisionOptions? supervisionOptions = null) :
    IDisposable,
    IAsyncDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<string, Process> _processes = new(
        StringComparer.OrdinalIgnoreCase);

    private ProcessRuntimeSupervision? _supervision;
    private readonly object _supervisionLock = new();
    private ProcessRuntimeSupervision Supervision
    {
        get { lock (_supervisionLock) return _supervision ??= new(_processes, supervisionOptions); }
    }

    public ResourceWebAppRuntimeStatus GetStatus(Resource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);

        return Supervision.GetStatus(resource.EffectiveResourceId);
    }

    public async ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        Resource resource,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resource);

        return await GetMonitoringSnapshotAsync(resource.EffectiveResourceId, cancellationToken);
    }

    public async ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(resourceId))
        {
            return null;
        }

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

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        ResourceAttributeId endpointAttributeId,
        ResourceWebAppProcessOptions options,
        Func<Resource, string?, object> createDefinition,
        string diagnosticPrefix,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        if (operationId != "start" && operationId != "stop" && operationId != "restart")
            return [ResourceDefinitionDiagnostic.Error($"{diagnosticPrefix}.operationUnsupported", "Unsupported process operation.", resource.EffectiveResourceId)];
        return await Supervision.ExecuteAsync(resource.EffectiveResourceId, operationId,
            token => StartAsync(resource, endpointAttributeId, options, createDefinition, diagnosticPrefix, displayName, token),
            cancellationToken);
    }

    private async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StartAsync(
        Resource resource,
        ResourceAttributeId endpointAttributeId,
        ResourceWebAppProcessOptions options,
        Func<Resource, string?, object> createDefinition,
        string diagnosticPrefix,
        string displayName,
        CancellationToken cancellationToken)
    {
        if (_processes.TryGetValue(resource.EffectiveResourceId, out var current) &&
            !current.HasExited)
        {
            return [];
        }

        var endpoint = resource.Attributes.GetString(endpointAttributeId);
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    $"{diagnosticPrefix}.endpointRequired",
                    $"{displayName} endpoint is required before the backing service can start.",
                    endpointAttributeId)
            ];
        }

        var workingDirectory = string.IsNullOrWhiteSpace(options.ServiceWorkingDirectory)
            ? Directory.GetCurrentDirectory()
            : options.ServiceWorkingDirectory;
        var projectPath = Path.IsPathRooted(options.ServiceProjectPath)
            ? options.ServiceProjectPath
            : Path.GetFullPath(options.ServiceProjectPath, workingDirectory);
        if (!File.Exists(projectPath))
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    $"{diagnosticPrefix}.serviceProjectMissing",
                    $"{displayName} service project file '{projectPath}' does not exist.",
                    resource.EffectiveResourceId)
            ];
        }

        var definitionsPath = WriteDefinition(
            resource,
            endpoint,
            options,
            createDefinition);
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--project");
        startInfo.ArgumentList.Add(projectPath);
        startInfo.ArgumentList.Add("--no-launch-profile");
        startInfo.ArgumentList.Add("--");
        startInfo.ArgumentList.Add("--urls");
        startInfo.ArgumentList.Add(endpoint);
        startInfo.Environment[options.DefinitionsEnvironmentVariable] = definitionsPath;
        startInfo.Environment[options.ResourceIdEnvironmentVariable] = resource.EffectiveResourceId;
        foreach (var (name, value) in options.EnvironmentVariables)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                startInfo.Environment[name] = value;
            }
        }

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        if (!process.Start())
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    $"{diagnosticPrefix}.serviceStartFailed",
                    $"{displayName} backing service process for '{resource.EffectiveResourceId}' did not start.",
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

        return await WaitForReadyAsync(
            process,
            resource,
            endpoint,
            options.StartupTimeout,
            diagnosticPrefix,
            displayName,
            cancellationToken);
    }

    private static string WriteDefinition(
        Resource resource,
        string? endpoint,
        ResourceWebAppProcessOptions options,
        Func<Resource, string?, object> createDefinition)
    {
        var directory = Path.Combine(options.DefinitionsDirectory, SanitizeFileName(resource.EffectiveResourceId));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, options.DefinitionsFileName);
        using var stream = File.Create(path);
        JsonSerializer.Serialize(stream, new[] { createDefinition(resource, endpoint) }, SerializerOptions);
        return path;
    }

    private static async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> WaitForReadyAsync(
        Process process,
        Resource resource,
        string endpoint,
        TimeSpan startupTimeout,
        string diagnosticPrefix,
        string displayName,
        CancellationToken cancellationToken)
    {
        using var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(2)
        };
        var healthUrl = $"{endpoint.TrimEnd('/')}/healthz";
        var deadline = DateTimeOffset.UtcNow.Add(startupTimeout);

        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (process.HasExited) break;

            try
            {
                using var response = await client.GetAsync(healthUrl, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    return [];
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
            }

            await Task.Delay(250, cancellationToken);
        }

        return
        [
            ResourceDefinitionDiagnostic.Error(
                $"{diagnosticPrefix}.serviceNotReady",
                $"{displayName} endpoint '{healthUrl}' did not become ready.".Trim(),
                resource.EffectiveResourceId)
        ];
    }

    public ValueTask DisposeAsync() => Supervision.DisposeAsync();
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private static void DisposeProcess(Process process)
    {
        try
        {
            process.Dispose();
        }
        catch
        {
        }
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

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return string.Concat(value.Select(character =>
            invalid.Contains(character) || character is ':' or '/' or '\\'
                ? '_'
                : character));
    }
}
