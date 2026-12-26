using CloudShell.Abstractions.ControlPlane;
using Spectre.Console;

namespace CloudShell.Cli;

internal sealed record LifecycleCommand(string StateDirectory, Uri? Destination, string? BearerToken, Guid? EventId, bool History) : CliCommand
{
    internal static LifecycleCommand Parse(string[] args)
    {
        var options = OptionReader.Read(args);
        Guid? id = options.Positionals switch
        {
            ["list"] => null,
            ["retry", var text] when Guid.TryParse(text, out var value) && value != Guid.Empty => value,
            _ => throw new CliUsageException("Use lifecycle list or lifecycle retry <event-id>.")
        };
        var destination = options.ReadOptionalUri("--control-plane");
        if (destination is not null) Validate(destination);
        var command = new LifecycleCommand(options.ReadString("--state-dir", ".cloudshell"), destination,
            options.ReadOptionalString("--bearer-token") ?? Environment.GetEnvironmentVariable("CLOUDSHELL_CONTROL_PLANE_TOKEN"),
            id, id is null && options.ReadFlag("--history"));
        options.ThrowIfUnreadOptions();
        return command;
    }

    private static void Validate(Uri url)
    {
        if (url.Scheme != "https" && !(url.Scheme == "http" && url.IsLoopback) ||
            url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0)
            throw new CliUsageException("Use an HTTPS or loopback HTTP Control Plane URL without credentials, query or fragment.");
    }

    internal async Task<int> ExecuteAsync(ControlPlaneTarget url, IAnsiConsole console, CancellationToken token)
    {
        Validate(url.Address);
        try
        {
            using var client = await ControlPlaneClientFactory.CreateAsync(url, BearerToken, token);
            if (EventId is { } id)
            {
                var result = await client.ControlPlane.RetryLifecycleEventAsync(id, token);
                console.WriteLine(result switch
                {
                    true => "Preparation completed.",
                    false => "Preparation could not be confirmed. Run cloudshell lifecycle list --history and check provisioning logs.",
                    null => "Event unavailable or no longer retryable."
                });
                return result == true ? 0 : 1;
            }

            var report = await client.ControlPlane.ReviewLifecycleEventsAsync(token);
            if (report is null)
            {
                console.WriteLine("Lifecycle events unavailable. Check the destination and administrative access.");
                return 1;
            }
            console.WriteLine($"Tenant {report.TenantId ?? "(none)"}  Environment {report.EnvironmentId}");
            if (report.Events.Count == 0) console.WriteLine("No creation events recorded.");
            foreach (var item in report.Events)
            {
                var state = item.CompletedUtc is { } completed ? $"completed {completed:u}" :
                    item.CanRetry ? "incomplete (retry available)" : "incomplete";
                console.WriteLine($"{item.EventId:D}  {item.Kind}  created {item.CreatedUtc:u}  {state}");
                WriteAttempts(item.Attempts);
            }
            WriteAttempts(report.TenantStartupAttempts, "Tenant startup checks");
            WriteAttempts(report.EnvironmentStartupAttempts, "Environment startup checks");
            return 0;
        }
        catch (Exception)
        {
            console.WriteLine("Lifecycle request failed. Check access and refresh the event list before retrying.");
            return 1;
        }

        void WriteAttempts(IReadOnlyList<PreparationAttempt> attempts, string? heading = null)
        {
            if (attempts.Count == 0) return;
            if (heading is not null) console.WriteLine(heading);
            foreach (var line in DescribeAttempts(attempts, History)) console.WriteLine(line);
        }
    }

    internal static IEnumerable<string> DescribeAttempts(IReadOnlyList<PreparationAttempt> attempts, bool history)
    {
        if (attempts.Count == 0) yield break;
        foreach (var attempt in attempts.Take(history ? attempts.Count : 1))
        {
            var source = attempt.Trigger switch
            {
                PreparationTrigger.Retry => "manual retry",
                PreparationTrigger.Startup => "startup",
                _ => attempt.Number > 1 ? "registration retry" : "registration"
            };
            var outcome = attempt.Outcome switch
            {
                PreparationOutcome.Succeeded => "succeeded",
                PreparationOutcome.NonZeroExit => $"failed with exit code {attempt.ExitCode}",
                PreparationOutcome.ScriptUnavailable => "script unavailable",
                PreparationOutcome.LaunchFailed => "could not launch script",
                PreparationOutcome.ExecutionFailed => "execution failed",
                PreparationOutcome.TimedOut => "timed out",
                _ => "unconfirmed, check external work before retrying"
            };
            yield return $"  #{attempt.Number} {source} — {outcome}";
            if (attempt.Trigger == PreparationTrigger.Retry)
            {
                if (attempt.RetryAudit is { } audit)
                {
                    yield return $"  Initiator fingerprint {audit.Actor}";
                    yield return $"  Access audit event {audit.AuditEventId:D}";
                }
                else yield return "  Initiator not recorded";
            }
            yield return $"  Attempt {attempt.AttemptId:N}";
            yield return $"  Started {attempt.StartedUtc:u}" +
                (attempt.FinishedUtc is { } finish ? $"  Finished {finish:u}" : "");
        }
        if (!history && attempts.Count > 1) yield return "  Use --history to see earlier attempts.";
        if (history && attempts[^1].Number > 1) yield return $"  Showing the latest {attempts.Count} of {attempts[0].Number} attempts.";
    }
}
