using System.Diagnostics;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Providers.Traefik;

public sealed record TraefikContainerCommandResult(int ExitCode, string Output, string Error);

public interface ITraefikContainerCommandRunner
{
    Task<TraefikContainerCommandResult> RunAsync(Resource? hostResource,
        IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

public sealed class ProcessTraefikContainerCommandRunner : ITraefikContainerCommandRunner
{
    public async Task<TraefikContainerCommandResult> RunAsync(Resource? hostResource,
        IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "docker",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        var endpoint = ResolveDockerHostEndpoint(hostResource);
        if (!string.IsNullOrWhiteSpace(endpoint))
        {
            startInfo.Environment["DOCKER_HOST"] = endpoint;
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Docker command could not be started.");
        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var output = await outputTask;
        var error = await errorTask;
        return new(process.ExitCode, output, error);
    }

    private static string? ResolveDockerHostEndpoint(Resource? hostResource)
    {
        if (hostResource?.ResourceAttributes.TryGetValue("docker.host.endpoint", out var endpoint) == true &&
            !string.IsNullOrWhiteSpace(endpoint))
        {
            return endpoint;
        }

        return null;
    }

}
