using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Observability;

namespace CloudShell.Abstractions.Tests;

public sealed class SignalFilterTests
{
    [Theory]
    [InlineData("  line 38  ")]
    [InlineData("REGION")]
    [InlineData("north")]
    [InlineData("trace-id")]
    [InlineData("span-id")]
    [InlineData("worker")]
    [InlineData("timeout")]
    public void SearchIncludesHiddenLogDetailsAndCombinesWithSeverity(string term)
    {
        var entry = new LogEntry(DateTimeOffset.UtcNow, "Failed\nLine 38", "ERR", "Worker",
            TraceId: "trace-id", SpanId: "span-id", ExceptionSummary: "Timeout",
            Attributes: new Dictionary<string, string> { ["region"] = "North" });
        var filter = new SignalFilter { Level = "Error", Search = term };
        Assert.True(filter.Matches(entry));
        Assert.False(filter.Matches(entry with { Severity = "Warn" }));
    }

    [Fact]
    public void ActivitySupportsFriendlyNamesAndActorAndResetsPageOnChanges()
    {
        var item = new ResourceEvent("api", "action.lifecycle.start", "Started",
            DateTimeOffset.UtcNow, "orders-team", ResourceSignalSeverity.Success);
        var filter = new SignalFilter { Page = 2 };
        filter.Search = "start action";
        Assert.Equal(0, filter.Page);
        Assert.True(filter.Matches(item, "Start action"));
        filter.Search = "orders";
        Assert.True(filter.Matches(item, "Start action"));
        filter.Page = 1;
        filter.Level = "Error";
        Assert.Equal(0, filter.Page);
        Assert.False(filter.Matches(item, "Start action"));
        filter.Clear();
        Assert.False(filter.Active);
        Assert.True(filter.Matches(item, "Start action"));
    }
}
