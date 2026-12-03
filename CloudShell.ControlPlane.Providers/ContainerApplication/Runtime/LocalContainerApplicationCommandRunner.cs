using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace CloudShell.ControlPlane.Providers;

public interface ILocalContainerApplicationCommandRunner
{
    ILocalContainerApplicationCommandRunner ForResource(string resourceId) => this;

    LocalContainerApplicationCommandResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        bool throwOnError = true,
        TimeSpan? timeout = null,
        string? workingDirectory = null);

    Task<LocalContainerApplicationCommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        bool throwOnError = true,
        TimeSpan? timeout = null,
        string? workingDirectory = null);
}

public sealed record LocalContainerApplicationCommandResult(
    int ExitCode,
    string Output,
    string Error)
{
    public const int TimeoutExitCode = -1;

    public const int UnavailableExitCode = -2;
}

public sealed class ProcessLocalContainerApplicationCommandRunner(
    IContainerHostCommandPlatform containerHostCommandPlatform,
    string? resourceId = null) :
    ILocalContainerApplicationCommandRunner
{
    public ILocalContainerApplicationCommandRunner ForResource(string resourceId) =>
        new ProcessLocalContainerApplicationCommandRunner(containerHostCommandPlatform, resourceId);

    public LocalContainerApplicationCommandResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        bool throwOnError = true,
        TimeSpan? timeout = null,
        string? workingDirectory = null) =>
        RunAsync(fileName, arguments, CancellationToken.None, throwOnError, timeout, workingDirectory)
            .ConfigureAwait(false)
            .GetAwaiter()
            .GetResult();

    public async Task<LocalContainerApplicationCommandResult> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        bool throwOnError = true,
        TimeSpan? timeout = null,
        string? workingDirectory = null)
    {
        var startInfo = CreateStartInfo(
            fileName,
            arguments,
            throwOnError,
            out var unavailableResult,
            out var commandPlan);
        if (unavailableResult is not null)
        {
            return unavailableResult;
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        using var timeoutCancellation = timeout is null
            ? null
            : new CancellationTokenSource(timeout.Value);
        using var linkedCancellation = timeoutCancellation is null
            ? null
            : CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeoutCancellation.Token);
        var waitCancellationToken = linkedCancellation?.Token ?? cancellationToken;
        Process? process = null;
        try
        {
            process = Process.Start(startInfo) ??
                throw new InvalidOperationException($"Command '{startInfo.FileName}' could not be started.");
            using var cancellationRegistration = waitCancellationToken.Register(
                static state => KillProcessTree((Process)state!),
                process);
            var outputTask = process.StandardOutput.ReadToEndAsync(waitCancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(waitCancellationToken);
            await process.WaitForExitAsync(waitCancellationToken).ConfigureAwait(false);
            var output = await outputTask.ConfigureAwait(false);
            var result = new LocalContainerApplicationCommandResult(
                process.ExitCode,
                commandPlan?.AdaptOutput(arguments, output) ?? output,
                ContainerCommandDiagnostics.RedactEnvironmentValues(arguments, await errorTask.ConfigureAwait(false)));
            if (throwOnError && result.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"Command '{startInfo.FileName} {ContainerCommandDiagnostics.FormatArguments(arguments)}' failed with exit code {result.ExitCode.ToString(CultureInfo.InvariantCulture)}: {result.Error}");
            }

            return result;
        }
        catch (OperationCanceledException) when (
            timeoutCancellation?.IsCancellationRequested == true &&
            !cancellationToken.IsCancellationRequested)
        {
            if (process is not null)
            {
                KillProcessTree(process);
            }

            return new LocalContainerApplicationCommandResult(
                LocalContainerApplicationCommandResult.TimeoutExitCode,
                string.Empty,
                $"Command '{startInfo.FileName} {ContainerCommandDiagnostics.FormatArguments(arguments)}' timed out.");
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            if (throwOnError)
            {
                throw;
            }

            return new LocalContainerApplicationCommandResult(
                LocalContainerApplicationCommandResult.UnavailableExitCode,
                string.Empty,
                exception.Message);
        }
        finally
        {
            process?.Dispose();
        }
    }

    private ProcessStartInfo CreateStartInfo(
        string fileName,
        IReadOnlyList<string> arguments,
        bool throwOnError,
        out LocalContainerApplicationCommandResult? unavailableResult,
        out ContainerHostCommandPlan? commandPlan)
    {
        unavailableResult = null;
        commandPlan = null;
        if (IsContainerRuntimeCommand(fileName))
        {
            commandPlan = resourceId is null
                ? containerHostCommandPlatform.CreatePlan()
                : containerHostCommandPlatform.CreatePlan(resourceId);
            if (!commandPlan.IsAvailable)
            {
                if (throwOnError)
                {
                    throw new InvalidOperationException(commandPlan.UnavailableReason);
                }

                unavailableResult = new LocalContainerApplicationCommandResult(
                    LocalContainerApplicationCommandResult.UnavailableExitCode,
                    string.Empty,
                    commandPlan.UnavailableReason ?? "Container runtime command is unavailable.");
                return new ProcessStartInfo(fileName);
            }

            return commandPlan.CreateStartInfo(arguments);
        }

        var startInfo = new ProcessStartInfo(fileName)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private static bool IsContainerRuntimeCommand(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        return string.Equals(name, "docker", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "podman", StringComparison.OrdinalIgnoreCase);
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
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
        }
    }
}

internal static class ContainerCommandDiagnostics
{
    public static string FormatArguments(IReadOnlyList<string> arguments)
    {
        var formatted = arguments.ToArray();
        foreach (var (index, valueStart) in EnvironmentAssignments(arguments))
        {
            formatted[index] = arguments[index][..valueStart] + "[redacted]";
        }

        return string.Join(' ', formatted);
    }

    public static string RedactEnvironmentValues(IReadOnlyList<string> arguments, string text)
    {
        var values = EnvironmentAssignments(arguments)
            .Select(assignment => arguments[assignment.Index][assignment.ValueStart..])
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(value => value.Length);
        foreach (var value in values)
        {
            text = text.Replace(value, "[redacted]", StringComparison.Ordinal);
        }

        return text;
    }

    private static IEnumerable<(int Index, int ValueStart)> EnvironmentAssignments(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            var start = 0;
            if (arguments[index] is "-e" or "--env" && index + 1 < arguments.Count)
            {
                index++;
            }
            else if (arguments[index].StartsWith("--env=", StringComparison.Ordinal))
            {
                start = 6;
            }
            else
            {
                continue;
            }

            var separator = arguments[index].IndexOf('=', start);
            if (separator >= 0)
            {
                yield return (index, separator + 1);
            }
        }
    }
}
