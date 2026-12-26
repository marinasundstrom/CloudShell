using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CloudShell.ControlPlane.Providers;

public sealed class LocalRabbitMQDockerRuntimeOptions
{
    private readonly Dictionary<string, LocalRabbitMQDockerDefinition> brokers =
        new(StringComparer.OrdinalIgnoreCase);

    public IDictionary<string, LocalRabbitMQDockerDefinition> Brokers => brokers;

    public LocalRabbitMQDockerRuntimeOptions AddBroker(
        string resourceId,
        string containerName,
        Action<LocalRabbitMQDockerDefinition>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);

        var definition = new LocalRabbitMQDockerDefinition
        {
            ContainerName = containerName
        };
        configure?.Invoke(definition);
        brokers[resourceId] = definition;
        return this;
    }
}

public sealed class LocalRabbitMQDockerDefinition
{
    public string ContainerName { get; set; } = string.Empty;

    public string? UsernameConfigurationKey { get; set; }

    public string? PasswordConfigurationKey { get; set; }

    public string Username { get; set; } =
        RabbitMQResourceDefaults.DefaultUsername;

    public string Password { get; set; } =
        RabbitMQResourceDefaults.DefaultPassword;

    public string? VirtualHostConfigurationKey { get; set; }

    public string? VirtualHost { get; set; }

    public string ContainerImage { get; set; } =
        RabbitMQResourceDefaults.ContainerImage;

    public TimeSpan RemoveTimeout { get; set; } = TimeSpan.FromSeconds(5);
}

public sealed class LocalRabbitMQDockerRuntimeHandler(
    ILocalRabbitMQDockerCommandRunner docker,
    IServiceScopeFactory scopeFactory,
    IHostEnvironment hostEnvironment,
    IConfiguration configuration,
    IOptions<LocalRabbitMQDockerRuntimeOptions> options,
    IRabbitMQBootstrapCredentialProvider bootstrapCredentials,
    IContainerHostCommandPlatform? commandPlatform = null,
    DirectoryLocalVolumeProvisioner? localVolumes = null,
    ResourceEnvironmentScope? environmentScope = null) : IRabbitMQRuntimeHandler
{
    private const string RuntimeLifecycleFailedDiagnosticCode =
        "application.rabbitmq.localDockerRuntimeLifecycleFailed";
    private const string RabbitMQDataPath = RabbitMQResourceDefaults.DataPath;
    private readonly LocalRabbitMQDockerRuntimeOptions options = options.Value;
    private readonly Dictionary<string, RabbitMQRuntimeStatus> statusByResourceId =
        new(StringComparer.OrdinalIgnoreCase);

    public RabbitMQRuntimeStatus GetStatus(Resource resource) =>
        TryGetDefinition(resource, out _) &&
        statusByResourceId.TryGetValue(resource.EffectiveResourceId, out var status)
            ? status
            : RabbitMQRuntimeStatus.Unknown;

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteLifecycleAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetDefinition(resource, out var definition))
        {
            return [];
        }

        var resourceId = resource.EffectiveResourceId;
        try
        {
            if (!options.Brokers.ContainsKey(resourceId))
                definition.ContainerName = await LocalRabbitMQDockerRuntimeDefinitions.ResolveContainerNameAsync(
                    resourceId, resource.Name, definition.ContainerName, docker, configuration, hostEnvironment, environmentScope, cancellationToken);

            switch (operationId.Value)
            {
                case ResourceActionIds.Start:
                    await StartAsync(resource, definition, cancellationToken);
                    statusByResourceId[resource.EffectiveResourceId] = RabbitMQRuntimeStatus.Running;
                    break;
                case ResourceActionIds.Stop:
                    await RemoveAsync(resourceId, definition, cancellationToken);
                    bootstrapCredentials.Forget(resource.EffectiveResourceId);
                    statusByResourceId[resource.EffectiveResourceId] = RabbitMQRuntimeStatus.Stopped;
                    break;
                case ResourceActionIds.Restart:
                    await RemoveAsync(resourceId, definition, cancellationToken);
                    bootstrapCredentials.Forget(resource.EffectiveResourceId);
                    await StartAsync(resource, definition, cancellationToken);
                    statusByResourceId[resource.EffectiveResourceId] = RabbitMQRuntimeStatus.Running;
                    break;
                default:
                    throw new NotSupportedException(
                        $"The local RabbitMQ Docker runtime does not support operation '{operationId}'.");
            }

            return [];
        }
        catch (Exception exception)
        {
            return
            [
                ResourceDefinitionDiagnostic.Error(
                    RuntimeLifecycleFailedDiagnosticCode,
                    exception.Message,
                    resource.EffectiveResourceId)
            ];
        }
    }

    private async Task StartAsync(
        Resource resource,
        LocalRabbitMQDockerDefinition definition,
        CancellationToken cancellationToken)
    {
        var resourceId = resource.EffectiveResourceId;
        var connectivity = commandPlatform?.CreatePlan(resourceId).Connectivity ?? ContainerHostConnectivity.Local;
        var status = await docker.ForResource(resourceId).RunAsync(
            ["container", "inspect", "--format", "{{.State.Status}}", definition.ContainerName],
            cancellationToken,
            throwOnError: false);
        if (status.ExitCode == 0)
        {
            if (string.Equals(status.Output.Trim(), "running", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await docker.ForResource(resourceId).RunAsync(["start", definition.ContainerName], cancellationToken);
            return;
        }

        var startup = RabbitMQResourceConfiguration.ResolveStartupConfiguration(
            resource,
            definition,
            configuration,
            bootstrapCredentials);
        var arguments = new List<string>
        {
            "run",
            "-d",
            "--name",
            definition.ContainerName,
            "--label",
            $"{ContainerHostRuntimeLabels.Role}=backing-service",
        };

        if (startup.Credentials is { } credentials)
        {
            arguments.Add("-e");
            arguments.Add($"RABBITMQ_DEFAULT_USER={credentials.UserName}");
            arguments.Add("-e");
            arguments.Add($"RABBITMQ_DEFAULT_PASS={credentials.Password}");
        }

        if (!string.IsNullOrWhiteSpace(startup.VirtualHost))
        {
            arguments.Add("-e");
            arguments.Add($"RABBITMQ_DEFAULT_VHOST={startup.VirtualHost}");
        }

        arguments.AddRange(
        [
            "-p",
            connectivity.FormatPort(ResolveEndpointPort(resource, "amqp", "tcp"), 5672)
        ]);

        if (TryResolveEndpointPort(resource, "management", "http", out var managementPort))
        {
            arguments.Add("-p");
            arguments.Add(connectivity.FormatPort(managementPort, 15672));
        }

        var volumeMount = await TryResolveRabbitMQDataMountAsync(resource, cancellationToken);
        if (volumeMount is not null)
        {
            Directory.CreateDirectory(volumeMount.SourcePath);
            arguments.Add("-v");
            arguments.Add($"{volumeMount.SourcePath}:{volumeMount.TargetPath}{(volumeMount.ReadOnly ? ":ro" : string.Empty)}");
        }

        arguments.Add(definition.ContainerImage);

        await RunRabbitMQContainerAsync(resourceId, definition, arguments, cancellationToken);
    }

    private async Task RunRabbitMQContainerAsync(
        string resourceId,
        LocalRabbitMQDockerDefinition definition,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var result = await docker.ForResource(resourceId).RunAsync(
            arguments,
            cancellationToken,
            throwOnError: false);
        if (result.ExitCode == 0)
        {
            return;
        }

        await RemoveAsync(resourceId, definition, cancellationToken);
        if (IsTransientMountSourceFailure(result))
        {
            await Task.Delay(500, cancellationToken);
            result = await docker.ForResource(resourceId).RunAsync(
                arguments,
                cancellationToken,
                throwOnError: false);
            if (result.ExitCode == 0)
            {
                return;
            }

            await RemoveAsync(resourceId, definition, cancellationToken);
        }

        throw new InvalidOperationException(
            $"Docker container creation failed with exit code {result.ExitCode.ToString(CultureInfo.InvariantCulture)}: {result.Error}");
    }

    private static bool IsTransientMountSourceFailure(LocalRabbitMQDockerCommandResult result) =>
        result.Error.Contains("creating mount source path", StringComparison.OrdinalIgnoreCase) &&
        result.Error.Contains("no such file or directory", StringComparison.OrdinalIgnoreCase);

    private async Task<ResolvedRabbitMQVolumeMount?> TryResolveRabbitMQDataMountAsync(
        Resource resource,
        CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var graphModel = scope.ServiceProvider.GetRequiredService<ResourceGraphModel>();
        var graphResolver = scope.ServiceProvider.GetRequiredService<ResourceGraphResolver>();
        var snapshot = await graphModel.GetSnapshotAsync(cancellationToken);
        var graphResolution = graphResolver.ResolveResourceAndDependencies(
            snapshot,
            resource.EffectiveResourceId);
        if (graphResolution.HasErrors)
        {
            throw new InvalidOperationException(string.Join(
                Environment.NewLine,
                graphResolution.Diagnostics.Select(diagnostic => diagnostic.Message)));
        }

        var rabbitResource = graphResolution.Target ?? resource;
        var volumeConsumer =
            rabbitResource.State.GetCapability<VolumeConsumerDefinition>(
                VolumeConsumerCapabilityProvider.CapabilityIdValue) ??
            rabbitResource.Capabilities.Get<VolumeConsumerDefinition>(
                VolumeConsumerCapabilityProvider.CapabilityIdValue);
        if (volumeConsumer is { Mounts: null })
        {
            throw new InvalidOperationException(
                "The RabbitMQ volume consumer capability is declared but does not include volume mounts.");
        }

        var mount = volumeConsumer?.Mounts?.FirstOrDefault(mount =>
            string.Equals(mount.TargetPath, RabbitMQDataPath, StringComparison.OrdinalIgnoreCase));
        if (mount is null)
        {
            return null;
        }

        var volume = FindResolvedResource(graphResolution.Resources, mount.Volume);
        var allocation = scope.ServiceProvider.GetService<IResourceStorage>();
        if (allocation is not null || volume.Type.TypeId == LocalVolumeResourceTypeProvider.ResourceTypeId)
        {
            FileSystemVolumeMountResolver.EnsureLocalContainerHost(resource, commandPlatform);
            var localPath = await FileSystemVolumeMountResolver.ResolveSourceAsync(
                volume, graphResolution.Resources, hostEnvironment.ContentRootPath, localVolumes, cancellationToken, allocation);
            return new(localPath, mount.TargetPath, mount.ReadOnly);
        }
        if (volume.Type.TypeId != CloudShellVolumeResourceTypeProvider.ResourceTypeId)
        {
            throw new InvalidOperationException(
                $"RabbitMQ data volume '{mount.Volume}' must be a '{CloudShellVolumeResourceTypeProvider.ResourceTypeId}' resource.");
        }

        var sourcePath = ResolveVolumeSourcePath(volume, graphResolution.Resources, mount.Volume);

        return new(
            sourcePath,
            mount.TargetPath,
            mount.ReadOnly);
    }

    private static Resource FindResolvedResource(
        IReadOnlyList<Resource> resources,
        string resourceId) =>
        resources.FirstOrDefault(resource =>
            string.Equals(
                resource.EffectiveResourceId,
                resourceId,
                StringComparison.OrdinalIgnoreCase)) ??
        throw new InvalidOperationException(
            $"Resource graph state '{resourceId}' was not resolved.");

    private string ResolveVolumeSourcePath(
        Resource volume,
        IReadOnlyList<Resource> resources,
        string volumeResourceId)
    {
        var directLocation = volume.Attributes.GetString(CloudShellVolumeResourceTypeProvider.Attributes.Location);
        if (!string.IsNullOrWhiteSpace(directLocation))
        {
            return ResolvePath(directLocation, subPath: null);
        }

        var storageResourceId = volume.State.StartupDependencies
            .Select(reference => reference.TryGetResourceId(out var resourceId) ? resourceId : null)
            .FirstOrDefault(resourceId => !string.IsNullOrWhiteSpace(resourceId)) ??
            throw new InvalidOperationException(
                $"RabbitMQ data volume '{volumeResourceId}' must declare a local path or reference a storage resource.");
        var storage = FindResolvedResource(resources, storageResourceId);
        if (storage.Type.TypeId != StorageResourceTypeProvider.ResourceTypeId)
        {
            throw new InvalidOperationException(
                $"RabbitMQ data volume '{volumeResourceId}' references '{storage.Type.TypeId}', expected '{StorageResourceTypeProvider.ResourceTypeId}'.");
        }

        var storageLocation = storage.Attributes.GetString(StorageResourceTypeProvider.Attributes.Location) ??
            throw new InvalidOperationException(
                $"Storage resource '{storage.EffectiveResourceId}' must declare a storage location.");
        var subPath = volume.Attributes.GetString(CloudShellVolumeResourceTypeProvider.Attributes.SubPath);
        return ResolvePath(storageLocation, subPath);
    }

    private async Task RemoveAsync(
        string resourceId,
        LocalRabbitMQDockerDefinition definition,
        CancellationToken cancellationToken) =>
        await docker.ForResource(resourceId).RunAsync(
            ["rm", "-f", definition.ContainerName],
            cancellationToken,
            throwOnError: false,
            commandTimeout: definition.RemoveTimeout);

    private string ResolvePath(
        string storageLocation,
        string? subPath)
    {
        var root = Path.IsPathRooted(storageLocation)
            ? storageLocation
            : Path.Combine(hostEnvironment.ContentRootPath, storageLocation);
        var path = string.IsNullOrWhiteSpace(subPath)
            ? root
            : Path.Combine(root, subPath);
        return Path.GetFullPath(path);
    }

    private static int ResolveEndpointPort(
        Resource resource,
        string endpointName,
        string protocol) =>
        TryResolveEndpointPort(resource, endpointName, protocol, out var port)
            ? port
            : throw new InvalidOperationException(
                $"The RabbitMQ resource must declare a '{endpointName}' endpoint request with a host port before it can be started.");

    private static bool TryResolveEndpointPort(
        Resource resource,
        string endpointName,
        string protocol,
        out int port)
    {
        var endpoint = resource.Attributes
            .GetObject<NetworkingEndpointRequestValue[]>(
                RabbitMQResourceTypeProvider.Attributes.EndpointRequests)?
            .FirstOrDefault(endpoint =>
                string.Equals(endpoint.Name, endpointName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(endpoint.Protocol, protocol, StringComparison.OrdinalIgnoreCase));

        if (endpoint?.Port is > 0)
        {
            port = endpoint.Port.Value;
            return true;
        }

        port = 0;
        return false;
    }

    private bool TryGetDefinition(
        Resource resource,
        out LocalRabbitMQDockerDefinition definition) =>
        LocalRabbitMQDockerRuntimeDefinitions.TryGetDefinition(
            resource.EffectiveResourceId,
            resource.Name,
            resource.Type.TypeId.ToString(),
            options,
            configuration,
            hostEnvironment,
            out definition, environmentScope);

    private sealed record ResolvedRabbitMQVolumeMount(
        string SourcePath,
        string TargetPath,
        bool ReadOnly);
}

internal static class LocalRabbitMQDockerRuntimeDefinitions
{
    public static bool TryGetDefinition(
        string resourceId,
        string resourceName,
        string resourceTypeId,
        LocalRabbitMQDockerRuntimeOptions options,
        IConfiguration configuration,
        IHostEnvironment hostEnvironment,
        out LocalRabbitMQDockerDefinition definition,
        ResourceEnvironmentScope? environmentScope = null)
    {
        if (options.Brokers.TryGetValue(resourceId, out definition!))
        {
            return true;
        }

        if (!string.Equals(
                resourceTypeId,
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        definition = new()
        {
            ContainerName = ResourceContainerNames.Create(resourceId, resourceName,
                environmentScope?.EnvironmentId ?? hostEnvironment.EnvironmentName, "rabbitmq",
                nameScope: configuration["CloudShell:RuntimeNameScope"] ?? (environmentScope is null ? ResolveRuntimeNameScope(configuration, hostEnvironment) : null),
                instanceId: environmentScope?.InstanceId, maxLength: 63)
        };
        return true;
    }

    internal static async Task<string> ResolveContainerNameAsync(
        string resourceId, string resourceName, string desiredName,
        ILocalRabbitMQDockerCommandRunner docker, IConfiguration configuration,
        IHostEnvironment hostEnvironment, ResourceEnvironmentScope? environmentScope,
        CancellationToken cancellationToken)
    {
        var runner = docker.ForResource(resourceId);
        var names = await runner.RunAsync(["ps", "-a", "--format", "{{.Names}}"], cancellationToken, throwOnError: false);
        if (names.ExitCode != 0)
            throw new InvalidOperationException("RabbitMQ container discovery failed. Check the container host connection.");
        var legacy = ResolveDefaultContainerName(resourceName, configuration, hostEnvironment);
        var roleIndex = desiredName.LastIndexOf("-rabbitmq", StringComparison.Ordinal);
        var identityIndex = desiredName.LastIndexOf('-', roleIndex - 1);
        var suffix = desiredName[identityIndex..];
        var matches = names.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => name == legacy || (name.StartsWith("cloudshell-", StringComparison.Ordinal) && name.EndsWith(suffix, StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal).ToArray();
        if (matches.Length > 1)
            throw new InvalidOperationException("Multiple RabbitMQ containers match this resource. Reconcile them before continuing.");
        if (matches.Length == 0) return desiredName;
        var inspection = await runner.RunAsync(["container", "inspect", "--format", "{{json .Config.Labels}}", matches[0]], cancellationToken, throwOnError: false);
        Dictionary<string, string>? labels = null;
        if (inspection.ExitCode == 0)
        {
            try { labels = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(inspection.Output); }
            catch (System.Text.Json.JsonException) { }
        }
        if (labels is null || !labels.TryGetValue("cloudshell.resource.id", out var owner) || owner != resourceId ||
            !labels.TryGetValue("cloudshell.managed", out var managed) || managed != "true" ||
            (environmentScope is not null &&
             (!labels.TryGetValue("cloudshell.instance.id", out var instance) || instance != environmentScope.InstanceId ||
              !labels.TryGetValue("cloudshell.environment.id", out var environment) || environment != environmentScope.EnvironmentId)))
            throw new InvalidOperationException("RabbitMQ container ownership could not be verified. No container action was performed.");
        return matches[0];
    }

    private static string ResolveDefaultContainerName(
        string resourceName,
        IConfiguration configuration,
        IHostEnvironment hostEnvironment)
    {
        var scope = ResolveRuntimeNameScope(configuration, hostEnvironment);
        var sanitizedResourceName = SanitizeDockerNamePart(resourceName);
        return TruncateDockerName($"cloudshell-{scope}-rabbitmq-{sanitizedResourceName}", maxLength: 63);
    }

    private static string ResolveRuntimeNameScope(
        IConfiguration configuration,
        IHostEnvironment hostEnvironment)
    {
        var configuredScope = configuration["CloudShell:RuntimeNameScope"];
        if (!string.IsNullOrWhiteSpace(configuredScope))
        {
            return SanitizeDockerNamePart(configuredScope);
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(hostEnvironment.ContentRootPath));
        return Convert
            .ToHexString(hashBytes, 0, 4)
            .ToLowerInvariant();
    }

    private static string SanitizeDockerNamePart(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value.ToLowerInvariant())
        {
            builder.Append(char.IsAsciiLetterOrDigit(character) ? character : '-');
        }

        var sanitized = builder
            .ToString()
            .Trim('-');
        return string.IsNullOrWhiteSpace(sanitized) ? "resource" : sanitized;
    }

    private static string TruncateDockerName(string name, int maxLength)
    {
        if (name.Length <= maxLength)
        {
            return name;
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(name));
        var suffix = Convert
            .ToHexString(hashBytes, 0, 4)
            .ToLowerInvariant();
        var prefixLength = Math.Max(1, maxLength - suffix.Length - 1);
        return $"{name[..prefixLength].TrimEnd('-')}-{suffix}";
    }
}

public interface ILocalRabbitMQDockerCommandRunner
{
    ILocalRabbitMQDockerCommandRunner ForResource(string resourceId) => this;

    LocalRabbitMQDockerCommandResult Run(
        IReadOnlyList<string> arguments,
        bool throwOnError = true);

    Task<LocalRabbitMQDockerCommandResult> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        bool throwOnError = true,
        TimeSpan? commandTimeout = null);
}

public sealed class ProcessLocalRabbitMQDockerCommandRunner(
    IContainerHostCommandPlatform commandPlatform,
    string? resourceId = null) : ILocalRabbitMQDockerCommandRunner
{
    public ILocalRabbitMQDockerCommandRunner ForResource(string resourceId) =>
        new ProcessLocalRabbitMQDockerCommandRunner(commandPlatform, resourceId);

    public LocalRabbitMQDockerCommandResult Run(
        IReadOnlyList<string> arguments,
        bool throwOnError = true) =>
        RunAsync(arguments, CancellationToken.None, throwOnError)
            .GetAwaiter()
            .GetResult();

    public async Task<LocalRabbitMQDockerCommandResult> RunAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        bool throwOnError = true,
        TimeSpan? commandTimeout = null)
    {
        var plan = resourceId is null ? commandPlatform.CreatePlan() : commandPlatform.CreatePlan(resourceId);
        if (!plan.IsAvailable)
        {
            if (throwOnError)
            {
                throw new InvalidOperationException(plan.UnavailableReason);
            }

            return new(
                -1,
                string.Empty,
                plan.UnavailableReason ?? "Container runtime command is unavailable.");
        }

        var startInfo = plan.CreateStartInfo(arguments);

        using var commandTimeoutSource = commandTimeout is { } timeout
            ? new CancellationTokenSource(timeout)
            : null;
        using var linkedCancellationSource = commandTimeoutSource is null
            ? null
            : CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                commandTimeoutSource.Token);
        var effectiveCancellationToken = linkedCancellationSource?.Token ?? cancellationToken;

        try
        {
            using var process = Process.Start(startInfo) ??
                throw new InvalidOperationException("Docker command could not be started.");
            using var cancellationRegistration = effectiveCancellationToken.Register(
                static state => KillProcessTree((Process)state!),
                process);
            var outputTask = process.StandardOutput.ReadToEndAsync(effectiveCancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(effectiveCancellationToken);
            await process.WaitForExitAsync(effectiveCancellationToken);
            var result = new LocalRabbitMQDockerCommandResult(
                process.ExitCode,
                await outputTask,
                await errorTask);
            if (throwOnError && result.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Docker command '{startInfo.FileName} {string.Join(' ', arguments)}' failed with exit code {result.ExitCode}: {result.Error}");
            }

            return result;
        }
        catch (OperationCanceledException) when (
            commandTimeoutSource?.IsCancellationRequested == true &&
            !cancellationToken.IsCancellationRequested)
        {
            var message = $"Docker command '{startInfo.FileName} {string.Join(' ', arguments)}' timed out after {commandTimeout!.Value.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds.";
            if (throwOnError)
            {
                throw new TimeoutException(message);
            }

            return new(
                -1,
                string.Empty,
                message);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            if (throwOnError)
            {
                throw;
            }

            return new(
                -1,
                string.Empty,
                exception.Message);
        }
    }

    private static void KillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit((int)TimeSpan.FromSeconds(1).TotalMilliseconds);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

}

public sealed record LocalRabbitMQDockerCommandResult(
    int ExitCode,
    string Output,
    string Error);
