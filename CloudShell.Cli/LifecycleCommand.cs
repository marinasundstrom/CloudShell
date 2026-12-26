using Spectre.Console;

namespace CloudShell.Cli;

internal sealed record LifecycleCommand(string StateDirectory, Uri? Destination, string? BearerToken, Guid? EventId) : CliCommand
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
            options.ReadOptionalString("--bearer-token") ?? Environment.GetEnvironmentVariable("CLOUDSHELL_CONTROL_PLANE_TOKEN"), id);
        options.ThrowIfUnreadOptions();
        return command;
    }

    private static void Validate(Uri url)
    {
        if (url.Scheme != "https" && !(url.Scheme == "http" && url.IsLoopback) ||
            url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0)
            throw new CliUsageException("Use an HTTPS or loopback HTTP Control Plane URL without credentials, query or fragment.");
    }

    internal async Task<int> ExecuteAsync(Uri url, IAnsiConsole console, CancellationToken token)
    {
        Validate(url);
        try
        {
            using var client = await ControlPlaneClientFactory.CreateAsync(url, BearerToken, token);
            if (EventId is { } id)
            {
                var result = await client.ControlPlane.RetryLifecycleEventAsync(id, token);
                console.WriteLine(result switch
                {
                    true => "Preparation completed.",
                    false => "Preparation could not be confirmed. Review lifecycle events and provisioning logs.",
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
            }
            return 0;
        }
        catch (Exception)
        {
            console.WriteLine("Lifecycle request failed. Check access and refresh the event list before retrying.");
            return 1;
        }
    }
}
