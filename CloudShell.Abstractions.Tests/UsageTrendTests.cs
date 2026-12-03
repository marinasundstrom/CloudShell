using System.Reflection;
using System.Collections;
using CloudShell.Hosting.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using CloudShell.Abstractions.Usage;
using UsagePage = CloudShell.Hosting.Components.Pages.Usage.Usage;

namespace CloudShell.Abstractions.Tests;

public sealed class UsageTrendTests
{
    [Theory]
    [InlineData("bytes", "60 B", "total")]
    [InlineData("%", "30 %", "average")]
    public void SummaryCombinesOnlySameMetricAndUnit(string unit, string expected, string operation)
    {
        using var services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        using var page = new UsagePage();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(UsagePage).GetProperty("L", flags)!.SetValue(page, services.GetRequiredService<IStringLocalizer<SharedResource>>());
        var now = DateTimeOffset.UtcNow;
        UsageStatistic Metric(string resource, string name, string metricUnit, double value) =>
            new(resource, name, metricUnit, 1, value, value, value, value, value, now, now);
        typeof(UsagePage).GetProperty("Statistics", flags)!.SetValue(page, new UsageStatistic[]
        {
            Metric("test:a", "memory.usage", unit, 20),
            Metric("test:b", "memory.usage", unit, 40),
            Metric("test:c", "memory.usage", "different-unit", 1000),
            Metric("test:a", "memory.working", unit, 5000)
        });
        var cards = (IEnumerable)typeof(UsagePage).GetMethod("BuildSummaryCards", flags)!.Invoke(page, null)!;
        var memory = cards.Cast<object>().Single(card => (string)card.GetType().GetProperty("Title")!.GetValue(card)! == "Memory");
        Assert.Equal(expected, memory.GetType().GetProperty("Value")!.GetValue(memory));
        Assert.Equal($"memory.usage · {operation} across 2 series", memory.GetType().GetProperty("Summary")!.GetValue(memory));
    }

    [Fact]
    public void ChartContainsOnlyRecordedSamplesEvenWhenEstimatesAreAvailable()
    {
        var first = DateTimeOffset.UtcNow.AddHours(-1);
        using var page = new UsagePage();
        typeof(UsagePage).GetProperty("RecentSamples", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(page, new UsageSample[]
            {
                new("cpu", "test:api", 40, first.AddHours(1), "%"),
                new("cpu", "test:api", 20, first, "%"),
                new("cpu", "test:other", 999, first, "%"),
                new("memory", "test:api", 999, first, "bytes")
            });
        var statistic = new UsageStatistic("test:api", "cpu", "%", 2, 60, 30, 20, 40, 40, first, first.AddHours(1));
        var panel = typeof(UsagePage).GetMethod("BuildUsagePanel", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(page, [statistic])!;
        Assert.Equal(new double[] { 20, 40 }, (IReadOnlyList<double>)panel.GetType().GetProperty("ChartValues")!.GetValue(panel)!);
        Assert.Equal(60d, panel.GetType().GetProperty("ProjectedOneHour")!.GetValue(panel));
    }
}
