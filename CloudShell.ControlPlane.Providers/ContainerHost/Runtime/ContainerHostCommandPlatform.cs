using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.Configuration;
using CloudShell.ResourceModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudShell.ControlPlane.Providers;

public interface IContainerHostCommandPlatform
{
    ContainerHostCommandPlan CreatePlan();

    ContainerHostCommandPlan CreatePlan(string resourceId) => CreatePlan();
}

public interface IContainerHostCommandAdapter
{
    bool CanHandle(ContainerHostDescriptor? host);

    string RuntimeName { get; }

    string ResolveExecutable(ContainerHostDescriptor? host);

    IReadOnlyList<string> AdaptArguments(IReadOnlyList<string> arguments);

    string AdaptOutput(
        IReadOnlyList<string> arguments,
        string output);

    void ConfigureEnvironment(
        ProcessStartInfo startInfo,
        ContainerHostDescriptor? host);
}

public sealed class ContainerHostCommandPlatform(
    IEnumerable<IContainerHostProvider> containerHostProviders,
    IHostToolResolver hostToolResolver,
    IEnumerable<IContainerHostCommandAdapter>? commandAdapters = null,
    IConfiguration? configuration = null,
    ResourceGraphModel? graph = null,
    IDefaultContainerHostSettingsProvider? defaultHostSettings = null,
    ResourceEnvironmentScope? environmentScope = null) : IContainerHostCommandPlatform
{
    public const string ExecutableMetadataKey = "cloudshell.executable";

    private readonly IReadOnlyList<IContainerHostCommandAdapter> commandAdapters =
        commandAdapters?.Any() == true
            ? commandAdapters.ToArray()
            : DefaultCommandAdapters;

    private static readonly IContainerHostCommandAdapter[] DefaultCommandAdapters =
    [
        new AppleContainerHostCommandAdapter(),
        new PodmanContainerHostCommandAdapter(),
        new DockerCompatibleContainerHostCommandAdapter()
    ];

    public ContainerHostCommandPlan CreatePlan() => CreatePlanCore(null);

    public ContainerHostCommandPlan CreatePlan(string resourceId) => CreatePlanCore(resourceId);

    private ContainerHostCommandPlan CreatePlanCore(string? resourceId)
    {
        var host = ResolveExplicitHost(resourceId) ??
            containerHostProviders.FirstOrDefault()?.GetDefaultHost();
        if (host is null && defaultHostSettings is not null)
        {
            var settings = defaultHostSettings.Get();
            host = new("cloudshell.container-host:default", "Default container host", settings.Kind,
                settings.Endpoint ?? string.Empty, IsDefault: true,
                ServiceHost: settings.ServiceHost, PortBindAddress: settings.PortBindAddress);
        }
        var docker = host is null ? configuration?.GetSection("CloudShell:Docker") : null;
        if (host is null && !string.IsNullOrWhiteSpace(docker?["Endpoint"]))
        {
            host = new("docker:default", "Default Docker host", ContainerHostKind.Docker,
                docker["Endpoint"]!.Trim(), IsDefault: true);
        }

        var adapter = commandAdapters.FirstOrDefault(candidate => candidate.CanHandle(host));
        if (adapter is null)
        {
            return ContainerHostCommandPlan.Unavailable(
                host,
                string.Empty,
                CreateMissingAdapterReason(host));
        }

        var executable = adapter.ResolveExecutable(host);
        if (hostToolResolver.IsAvailable(executable))
        {
            return ContainerHostCommandPlan.Available(host, executable, adapter) with
            {
                SystemLabels = CreateSystemLabels(resourceId),
                Connectivity = adapter is DockerCompatibleContainerHostCommandAdapter
                    ? ContainerHostConnectivity.Resolve(
                        string.IsNullOrWhiteSpace(host?.Endpoint) ? DiscoverDockerEndpoint(executable) : host.Endpoint,
                        host?.ServiceHost ?? docker?["ServiceHost"],
                        host?.PortBindAddress ?? docker?["PortBindAddress"])
                    : ContainerHostConnectivity.Resolve(null, host?.ServiceHost, host?.PortBindAddress)
            };
        }

        return ContainerHostCommandPlan.Unavailable(
            host,
            executable,
            CreateUnavailableReason(host, executable, adapter.RuntimeName));
    }

    private IReadOnlyDictionary<string, string> CreateSystemLabels(string? resourceId)
    {
        if (resourceId is null) return new Dictionary<string, string>();
        var labels = new Dictionary<string, string>
        {
            ["cloudshell.managed"] = "true",
            ["cloudshell.resource.id"] = resourceId
        };
        if (environmentScope is not null)
        {
            labels["cloudshell.instance.id"] = environmentScope.InstanceId;
            labels["cloudshell.environment.id"] = environmentScope.EnvironmentId;
        }
        var resource = graph?.GetSnapshotIfAvailable()?.Resources.FirstOrDefault(r =>
            string.Equals(r.EffectiveResourceId, resourceId, StringComparison.OrdinalIgnoreCase));
        if (resource is not null)
        {
            labels["cloudshell.resource.name"] = resource.Name;
            if (!string.IsNullOrWhiteSpace(resource.DisplayName))
                labels["cloudshell.resource.display-name"] = resource.DisplayName;
            labels["cloudshell.resource.type"] = resource.TypeId.ToString();
            if (resource.Metadata?.GetValueOrDefault("resourceGroup.id") is { } group)
                labels["cloudshell.resource.group"] = group;
        }
        return labels;
    }

    private ContainerHostDescriptor? ResolveExplicitHost(string? resourceId)
    {
        if (resourceId is null || graph?.GetSnapshotIfAvailable() is not { } snapshot)
        {
            return null;
        }

        var resource = snapshot.Resources.FirstOrDefault(candidate =>
            string.Equals(candidate.EffectiveResourceId, resourceId, StringComparison.OrdinalIgnoreCase));
        if (resource is null ||
            !ContainerApplicationResourceTypeProvider.TryGetContainerHostResourceId(resource, out var hostId))
        {
            return null;
        }

        var host = snapshot.Resources.FirstOrDefault(candidate =>
            string.Equals(candidate.EffectiveResourceId, hostId, StringComparison.OrdinalIgnoreCase));
        if (host is null)
        {
            throw new InvalidOperationException($"Container host '{hostId}' is missing from the resource graph.");
        }

        var attributes = host.ResourceAttributes;
        var isDockerHost = host.TypeId == DockerHostResourceTypeProvider.ResourceTypeId;
        var kind = isDockerHost
            ? ContainerHostKind.Docker
            : Enum.TryParse<ContainerHostKind>(
                attributes.GetValueOrDefault(ContainerHostResourceTypeProvider.Attributes.HostKind),
                ignoreCase: true, out var parsed) ? parsed : ContainerHostKind.Docker;
        var endpoint = attributes.GetValueOrDefault(isDockerHost
            ? DockerHostResourceTypeProvider.Attributes.Endpoint
            : ContainerHostResourceTypeProvider.Attributes.Endpoint);
        var serviceHost = attributes.GetValueOrDefault(ContainerHostResourceTypeProvider.Attributes.ServiceHost);
        var bindAddress = attributes.GetValueOrDefault(ContainerHostResourceTypeProvider.Attributes.PortBindAddress);
        const string localDockerEndpoint = "unix:///var/run/docker.sock";
        if (hostId == ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId &&
            kind == ContainerHostKind.Docker &&
            endpoint is null or localDockerEndpoint &&
            serviceHost is null && bindAddress is null)
        {
            return null;
        }

        return new(hostId, host.DisplayName ?? host.Name, kind, endpoint ?? localDockerEndpoint,
            ServiceHost: serviceHost, PortBindAddress: bindAddress);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> dockerEndpoints = new();

    private string DiscoverDockerEndpoint(string executable) =>
        dockerEndpoints.GetOrAdd(executable, static command =>
        {
            var context = Environment.GetEnvironmentVariable("DOCKER_CONTEXT");
            var endpoint = Environment.GetEnvironmentVariable("DOCKER_HOST");
            if (string.IsNullOrWhiteSpace(context) && !string.IsNullOrWhiteSpace(endpoint))
            {
                return endpoint;
            }

            var startInfo = new ProcessStartInfo(command)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var argument in new[] { "context", "inspect", "--format", "{{.Endpoints.docker.Host}}" })
            {
                startInfo.ArgumentList.Add(argument);
            }

            try
            {
                using var process = Process.Start(startInfo);
                if (process is null)
                {
                    return string.Empty;
                }

                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(2_000))
                {
                    process.Kill(entireProcessTree: true);
                    return string.Empty;
                }

                return process.ExitCode == 0 ? output.GetAwaiter().GetResult().Trim() : string.Empty;
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                return string.Empty;
            }
        });

    internal static string ResolveExecutable(
        ContainerHostDescriptor? host,
        string defaultExecutable) =>
        host?.HostMetadata.TryGetValue(ExecutableMetadataKey, out var executable) == true &&
        !string.IsNullOrWhiteSpace(executable)
            ? executable.Trim()
            : defaultExecutable;

    private static string CreateMissingAdapterReason(ContainerHostDescriptor? host)
    {
        var kind = host?.Kind.ToString() ?? ContainerHostKind.Docker.ToString();
        return
            $"Container host kind '{kind}' does not have a registered command adapter. Register an {nameof(IContainerHostCommandAdapter)} for this runtime before dispatching container commands.";
    }

    private static string CreateUnavailableReason(
        ContainerHostDescriptor? host,
        string executable,
        string runtime)
    {
        if (host?.HostMetadata.ContainsKey(ExecutableMetadataKey) == true)
        {
            return
                $"Configured {runtime} executable '{executable}' is unavailable. Update container host metadata '{ExecutableMetadataKey}' or install the executable on the host PATH.";
        }

        return
            $"{runtime} executable '{executable}' is unavailable. Install {runtime} or configure container host metadata '{ExecutableMetadataKey}' with an executable path.";
    }
}

public sealed record ContainerHostCommandPlan(
    ContainerHostDescriptor? Host,
    string Executable,
    string? UnavailableReason,
    IContainerHostCommandAdapter? Adapter = null)
{
    public IReadOnlyDictionary<string, string> SystemLabels { get; init; } = new Dictionary<string, string>();

    public bool IsAvailable => UnavailableReason is null;

    public ContainerHostConnectivity Connectivity { get; init; } = ContainerHostConnectivity.Local;

    public static ContainerHostCommandPlan Available(
        ContainerHostDescriptor? host,
        string executable,
        IContainerHostCommandAdapter adapter) =>
        new(host, executable, null, adapter);

    public static ContainerHostCommandPlan Unavailable(
        ContainerHostDescriptor? host,
        string executable,
        string reason) =>
        new(host, executable, reason);

    public ProcessStartInfo CreateStartInfo(IReadOnlyList<string> arguments)
    {
        if (!IsAvailable)
        {
            throw new InvalidOperationException(UnavailableReason);
        }

        var startInfo = new ProcessStartInfo(Executable)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        Adapter!.ConfigureEnvironment(startInfo, Host);
        // Labels are creation metadata; inspection, exec and lifecycle commands retain their arguments.
        var labeledArguments = arguments;
        if (arguments.Count > 0 && arguments[0] is "run" or "create" && SystemLabels.Count > 0)
        {
            var labeled = new List<string> { arguments[0] };
            foreach (var label in SystemLabels) { labeled.Add("--label"); labeled.Add($"{label.Key}={label.Value}"); }
            labeled.AddRange(arguments.Skip(1));
            labeledArguments = labeled;
        }
        foreach (var argument in Adapter.AdaptArguments(labeledArguments))
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    public string AdaptOutput(
        IReadOnlyList<string> arguments,
        string output) =>
        Adapter?.AdaptOutput(arguments, output) ?? output;
}

public sealed class DockerCompatibleContainerHostCommandAdapter : IContainerHostCommandAdapter
{
    public bool CanHandle(ContainerHostDescriptor? host) =>
        host is null ||
        host.Kind is ContainerHostKind.Docker or ContainerHostKind.DockerCompatible;

    public string RuntimeName => "Docker";

    public string ResolveExecutable(ContainerHostDescriptor? host) =>
        ContainerHostCommandPlatform.ResolveExecutable(host, "docker");

    public IReadOnlyList<string> AdaptArguments(IReadOnlyList<string> arguments) => arguments;

    public string AdaptOutput(IReadOnlyList<string> arguments, string output) => output;

    public void ConfigureEnvironment(
        ProcessStartInfo startInfo,
        ContainerHostDescriptor? host)
    {
        if (!string.IsNullOrWhiteSpace(host?.Endpoint))
        {
            startInfo.Environment.Remove("DOCKER_CONTEXT");
            startInfo.Environment["DOCKER_HOST"] = host.Endpoint;
        }
    }
}

public sealed class PodmanContainerHostCommandAdapter : IContainerHostCommandAdapter
{
    public bool CanHandle(ContainerHostDescriptor? host) =>
        host?.Kind == ContainerHostKind.Podman;

    public string RuntimeName => "Podman";

    public string ResolveExecutable(ContainerHostDescriptor? host) =>
        ContainerHostCommandPlatform.ResolveExecutable(host, "podman");

    public IReadOnlyList<string> AdaptArguments(IReadOnlyList<string> arguments) => arguments;

    public string AdaptOutput(IReadOnlyList<string> arguments, string output) => output;

    public void ConfigureEnvironment(
        ProcessStartInfo startInfo,
        ContainerHostDescriptor? host)
    {
        if (!string.IsNullOrWhiteSpace(host?.Endpoint))
        {
            startInfo.Environment["CONTAINER_HOST"] = host.Endpoint;
        }
    }
}

public sealed partial class AppleContainerHostCommandAdapter : IContainerHostCommandAdapter
{
    public bool CanHandle(ContainerHostDescriptor? host) =>
        host?.Kind == ContainerHostKind.AppleContainer;

    public string RuntimeName => "Apple Container";

    public string ResolveExecutable(ContainerHostDescriptor? host) =>
        ContainerHostCommandPlatform.ResolveExecutable(host, "container");

    public IReadOnlyList<string> AdaptArguments(IReadOnlyList<string> arguments)
    {
        if (arguments.SequenceEqual(new[] { "ps", "-a", "--format", "{{.Names}}" }))
            return ["list", "--all", "--quiet"];

        if (IsDockerInspect(arguments))
        {
            return ["inspect", arguments[^1]];
        }

        if (arguments.Count >= 3 &&
            string.Equals(arguments[0], "container", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(arguments[1], "inspect", StringComparison.OrdinalIgnoreCase))
        {
            return ["inspect", .. arguments.Skip(2)];
        }

        if (arguments.Count >= 3 &&
            string.Equals(arguments[0], "rm", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(arguments[1], "-f", StringComparison.OrdinalIgnoreCase))
        {
            return ["delete", "--force", .. arguments.Skip(2)];
        }

        if (arguments.Count >= 3 &&
            string.Equals(arguments[0], "network", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(arguments[1], "rm", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(arguments[1], "remove", StringComparison.OrdinalIgnoreCase)))
        {
            return ["network", "delete", .. arguments.Skip(2)];
        }

        if (arguments.Count > 0 &&
            string.Equals(arguments[0], "run", StringComparison.OrdinalIgnoreCase))
        {
            return RemoveOptionWithValue(arguments, "--network-alias");
        }

        if (arguments.Count > 0 &&
            string.Equals(arguments[0], "logs", StringComparison.OrdinalIgnoreCase))
        {
            return AdaptLogArguments(arguments);
        }

        return arguments;
    }

    public string AdaptOutput(
        IReadOnlyList<string> arguments,
        string output)
    {
        if (IsDockerInspect(arguments))
        {
            return AdaptInspectOutput(arguments[3], output);
        }

        return output;
    }

    public void ConfigureEnvironment(
        ProcessStartInfo startInfo,
        ContainerHostDescriptor? host)
    {
    }

    private static bool IsDockerInspect(IReadOnlyList<string> arguments) =>
        arguments.Count >= 5 &&
        string.Equals(arguments[0], "container", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(arguments[1], "inspect", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(arguments[2], "--format", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> RemoveOptionWithValue(
        IReadOnlyList<string> arguments,
        string option)
    {
        var adapted = new List<string>(arguments.Count);
        for (var index = 0; index < arguments.Count; index++)
        {
            if (string.Equals(arguments[index], option, StringComparison.OrdinalIgnoreCase))
            {
                index++;
                continue;
            }

            adapted.Add(arguments[index]);
        }

        return adapted;
    }

    private static IReadOnlyList<string> AdaptLogArguments(IReadOnlyList<string> arguments)
    {
        var adapted = new List<string>(arguments.Count);
        for (var index = 0; index < arguments.Count; index++)
        {
            switch (arguments[index])
            {
                case "--timestamps":
                    continue;
                case "--until":
                    index++;
                    continue;
                case "--tail":
                    adapted.Add("-n");
                    break;
                default:
                    adapted.Add(arguments[index]);
                    break;
            }
        }

        return adapted;
    }

    private static string AdaptInspectOutput(string format, string output)
    {
        try
        {
            using var document = JsonDocument.Parse(output);
            if (document.RootElement.ValueKind != JsonValueKind.Array ||
                document.RootElement.GetArrayLength() == 0)
            {
                return output;
            }

            var container = document.RootElement[0];
            if (string.Equals(format, "{{.State.Status}}", StringComparison.Ordinal))
            {
                return container.TryGetProperty("status", out var status) &&
                    status.TryGetProperty("state", out var state)
                        ? state.GetString() ?? string.Empty
                        : string.Empty;
            }

            var labelMatch = DockerLabelFormat().Match(format);
            if (labelMatch.Success &&
                container.TryGetProperty("configuration", out var configuration) &&
                configuration.TryGetProperty("labels", out var labels) &&
                labels.TryGetProperty(labelMatch.Groups["name"].Value, out var value))
            {
                return value.GetString() ?? string.Empty;
            }

            return output;
        }
        catch (JsonException)
        {
            return output;
        }
    }

    [GeneratedRegex("^\\{\\{ index \\.Config\\.Labels \\\"(?<name>[^\\\"]+)\\\" \\}\\}$")]
    private static partial Regex DockerLabelFormat();
}

public static class ContainerHostCommandPlatformServiceCollectionExtensions
{
    public static IServiceCollection AddContainerHostCommandPlatform(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IHostToolResolver, PathHostToolResolver>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IContainerHostCommandAdapter, AppleContainerHostCommandAdapter>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IContainerHostCommandAdapter, PodmanContainerHostCommandAdapter>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IContainerHostCommandAdapter, DockerCompatibleContainerHostCommandAdapter>());
        services.TryAddSingleton<IContainerHostCommandPlatform, ContainerHostCommandPlatform>();
        return services;
    }
}
