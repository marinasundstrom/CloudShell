using System.Reflection;
using CloudShell.Abstractions.Usage;
using UsagePage = CloudShell.Hosting.Components.Pages.Usage.Usage;

namespace CloudShell.Abstractions.Tests;

public sealed class UsageTrendTests
{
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
