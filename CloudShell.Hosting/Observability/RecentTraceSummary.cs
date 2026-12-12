using System.Globalization;
using CloudShell.Abstractions.Observability;

namespace CloudShell.Hosting.Observability;

internal sealed record RecentTraceSummary(
    string TraceId,
    string RouteResourceId,
    string EntryOperation,
    string EntryStatus,
    int SpanCount,
    int ErrorSpanCount,
    string? ErrorSpanId,
    bool EntryHasError,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    TimeSpan Duration,
    string Services,
    TraceSpan? Match = null)
{
    public bool NeedsAttention => !EntryHasError && ErrorSpanCount > 0;

    public int AttentionRank => EntryHasError ? 2 : NeedsAttention ? 1 : 0;

    public static IOrderedEnumerable<RecentTraceSummary> NewestFirst(IEnumerable<RecentTraceSummary> traces) =>
        traces.OrderByDescending(trace => trace.EndedAt)
            .ThenByDescending(trace => trace.Duration)
            .ThenBy(trace => trace.EntryOperation, StringComparer.OrdinalIgnoreCase);

    // Re-exports can repeat spans. Span IDs are unique only within a trace.
    public static IEnumerable<TraceSpan> UniqueSpans(IEnumerable<TraceSpan> spans) =>
        spans.GroupBy(span => span.TraceId, StringComparer.OrdinalIgnoreCase)
            .SelectMany(group => group.DistinctBy(span => span.SpanId, StringComparer.OrdinalIgnoreCase));

    public static IEnumerable<RecentTraceSummary> FromSpans(IEnumerable<TraceSpan> uniqueSpans, string? search = null)
    {
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        foreach (var group in uniqueSpans.GroupBy(span => span.TraceId, StringComparer.OrdinalIgnoreCase))
        {
            var ordered = group.OrderBy(span => span.StartTime).ToArray();
            var first = ordered[0];
            var entry = ordered.FirstOrDefault(span => string.IsNullOrWhiteSpace(span.ParentSpanId)) ?? first;
            var match = term is null ? null :
                ordered.FirstOrDefault(span => span.SpanId.Equals(term, StringComparison.OrdinalIgnoreCase)) ??
                ordered.FirstOrDefault(span => span.Name.Contains(term, StringComparison.OrdinalIgnoreCase)) ??
                ordered.FirstOrDefault(span => span.ServiceName.Contains(term, StringComparison.OrdinalIgnoreCase));
            if (term is not null && match is null && !first.TraceId.Contains(term, StringComparison.OrdinalIgnoreCase))
                continue;
            var errors = ordered.Where(IsErrorSpan).ToArray();
            var entryFailed = IsErrorSpan(entry);
            var end = ordered.Max(span => span.StartTime.Add(span.Duration));
            var services = ordered.Select(span => span.ServiceName).Distinct(StringComparer.OrdinalIgnoreCase);
            yield return new RecentTraceSummary(
                first.TraceId, entry.ResourceId, entry.Name, entry.Status, ordered.Length,
                errors.Length, entryFailed ? entry.SpanId : errors.FirstOrDefault()?.SpanId,
                entryFailed, first.StartTime, end,
                end - first.StartTime, string.Join(", ", services), match);
        }
    }

    // OpenTelemetry span status uses Unset, Ok, and Error. Treat any status
    // outside Unset/Ok as an error signal without HTTP-specific assumptions.
    public static bool IsErrorSpan(TraceSpan span) =>
        !string.IsNullOrWhiteSpace(span.Status) &&
        !string.Equals(span.Status, "Unset", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(span.Status, "Ok", StringComparison.OrdinalIgnoreCase);

    public static string FormatDuration(TimeSpan duration) =>
        duration.TotalSeconds >= 1
            ? $"{duration.TotalSeconds.ToString("0.##", CultureInfo.InvariantCulture)}s"
            : $"{duration.TotalMilliseconds.ToString("0.#", CultureInfo.InvariantCulture)}ms";
}
