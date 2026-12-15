using CloudShell.Abstractions.Logs;

namespace CloudShell.Hosting.ResourceManager;

internal static class LogSourceResourceFilter
{
    // A runtime producer (for example a replica) can differ from the source owner.
    public static bool Matches(LogSource source, string resourceId) =>
        string.Equals(source.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(source.ProducerResourceId, resourceId, StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<string> GetResourceIds(IEnumerable<LogSource> sources) =>
        sources.SelectMany(source => new[] { source.ResourceId, source.ProducerResourceId })
            .OfType<string>()
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
}
