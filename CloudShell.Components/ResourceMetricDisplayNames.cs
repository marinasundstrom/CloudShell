namespace CloudShell.Components;

/// <summary>Fallback labels for built-in monitoring signals. Provider-authored labels take precedence.</summary>
public static class ResourceMetricDisplayNames
{
    /// <summary>Returns a localizable label for a known signal, or the unchanged identifier for an extension signal.</summary>
    public static string GetDefault(string name) => name.ToLowerInvariant() switch
    {
        "resource.cpu.usage" => "CPU usage",
        "resource.cpu.total" => "CPU time",
        "resource.memory.usage" => "Memory usage",
        "resource.memory.limit" => "Memory limit",
        "resource.memory.usagepercent" => "Memory usage percent",
        "resource.memory.workingset" => "Working set",
        "resource.memory.private" => "Private memory",
        "resource.network.rxbytes" => "Network received",
        "resource.network.txbytes" => "Network sent",
        "resource.block.readbytes" => "Block read",
        "resource.block.writebytes" => "Block written",
        "resource.process.count" => "Process count",
        "resource.process.threads" => "Thread count",
        "resource.process.uptime" => "Process uptime",
        _ => name
    };
}
