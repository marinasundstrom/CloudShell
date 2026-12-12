using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Hosting.Observability;

/// <summary>Local filters over the already authorized, loaded signal window.</summary>
internal sealed class SignalFilter
{
    public string Search { get; set { if (field != value) { field = value; Page = 0; } } } = "";
    public string Level { get; set { if (field != value) { field = value; Page = 0; } } } = "all";
    public int Page { get; set; }
    public bool Active => Level != "all" || !string.IsNullOrWhiteSpace(Search);

    public void Clear()
    {
        Search = "";
        Level = "all";
        Page = 0;
    }

    public static string Severity(LogEntry entry) => entry.Severity?.Trim().ToLowerInvariant() switch
    {
        "error" or "err" => "Error",
        "fatal" or "critical" => "Critical",
        "warn" or "warning" => "Warning",
        "trace" => "Trace",
        "debug" => "Debug",
        "info" or "information" => "Information",
        _ => string.IsNullOrWhiteSpace(entry.Severity) ? "Unspecified" : entry.Severity.Trim()
    };

    public static string Severity(ResourceEvent item) => ResourceSignalSeverityParser.ToLevel(item.Severity);

    public bool Matches(ResourceEvent item, string displayName) =>
        (Level == "all" || Level == Severity(item)) &&
        (string.IsNullOrWhiteSpace(Search) || Contains(item.Message) || Contains(displayName) || Contains(item.EventType) ||
         Contains(item.TriggeredBy) || Contains(item.TraceId) || Contains(item.SpanId));

    public bool Matches(LogEntry entry) =>
        (Level == "all" || Level == Severity(entry)) &&
        (string.IsNullOrWhiteSpace(Search) || Contains(entry.Message) || Contains(entry.Source) ||
         Contains(entry.Category) || Contains(entry.EventId) || Contains(entry.ExceptionSummary) ||
         Contains(entry.TraceId) || Contains(entry.SpanId) ||
         entry.Attributes?.Any(pair => Contains(pair.Key) || Contains(pair.Value)) == true);

    private bool Contains(string? value) => value?.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase) == true;
}
