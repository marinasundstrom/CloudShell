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
    [Fact]
    public void ActiveFiltersStaySelectableWithoutMatchingSamples()
    {
        using var services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        using var page = new UsagePage();
        Microsoft.AspNetCore.Components.ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(page.ResourceId)] = "test:broker",
            [nameof(page.UsageName)] = "Resource.Network.RxBytes"
        }).SetParameterProperties(page);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(UsagePage).GetProperty("L", flags)!.SetValue(page, services.GetRequiredService<IStringLocalizer<SharedResource>>());
        var now = DateTimeOffset.UtcNow;
        UsageStatistic Metric(string resource, string name) =>
            new(resource, name, null, 1, 1, 1, 1, 1, 1, now, now);
        string[] Names() => ((IEnumerable<string>)typeof(UsagePage).GetMethod("GetUsageNameOptions", flags)!.Invoke(page, null)!).ToArray();
        var resources = (IEnumerable)typeof(UsagePage).GetMethod("GetResourceOptions", flags)!.Invoke(page, null)!;
        var option = Assert.Single(resources.Cast<object>());
        Assert.Equal(page.ResourceId, option.GetType().GetProperty("ResourceId")!.GetValue(option));
        Assert.Equal(["Resource.Network.RxBytes"], Names());

        typeof(UsagePage).GetProperty("AllStatistics", flags)!.SetValue(page, new[]
        {
            Metric("test:broker", "resource.network.rxBytes"),
            Metric("test:broker", "resource.cpu.usage"),
            Metric("test:other", "custom.latency")
        });
        Assert.Equal(["resource.cpu.usage", "Resource.Network.RxBytes"], Names());
    }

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
        var panels = typeof(UsagePage).GetMethod("BuildUsagePanels", flags)!.Invoke(page, null);
        var cards = (IEnumerable)typeof(UsagePage).GetMethod("BuildSummaryCards", flags)!.Invoke(page, [panels])!;
        var memory = cards.Cast<object>().Single(card => (string)card.GetType().GetProperty("Title")!.GetValue(card)! == "Memory");
        Assert.Equal(expected, memory.GetType().GetProperty("Value")!.GetValue(memory));
        Assert.Equal($"memory.usage · {operation} across 2 series", memory.GetType().GetProperty("Summary")!.GetValue(memory));
    }

    [Theory]
    [InlineData("resource.cpu.usage", "CPU usage")]
    [InlineData("resource.network.rxBytes", "Network received")]
    [InlineData("resource.network.txBytes", "Network sent")]
    [InlineData("vendor.cpu.custom", "vendor.cpu.custom")]
    public void MissingDisplayNamesUseKnownFallbacksWithoutGuessingExtensionLabels(string name, string expected)
    {
        Assert.Equal(expected, CloudShell.Components.ResourceMetricDisplayNames.GetDefault(name));
    }

    [Fact]
    public void DisplayNamesBelongToTheirResourceAndPreferLatestNonEmptyProviderLabel()
    {
        using var services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        using var page = new UsagePage();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(UsagePage).GetProperty("L", flags)!.SetValue(page, services.GetRequiredService<IStringLocalizer<SharedResource>>());
        var now = DateTimeOffset.UtcNow;
        UsageSample Sample(string resource, string label, int seconds) => new("resource.cpu.usage", resource, 10, now.AddSeconds(seconds), "%",
            new Dictionary<string, string> { [UsageAttributeNames.DisplayName] = label });
        typeof(UsagePage).GetProperty("RecentSamples", flags)!.SetValue(page, new UsageSample[]
        {
            Sample("a", "Old label", 0), Sample("a", "Worker CPU", 1), Sample("a", " ", 2),
            Sample("b", "Database CPU", 3)
        });
        string Label(string resource) => (string)typeof(UsagePage).GetMethod("GetUsageDisplayName", flags)!.Invoke(page, ["resource.cpu.usage", resource])!;
        Assert.Equal("Worker CPU", Label("a"));
        Assert.Equal("Database CPU", Label("b"));
        Assert.Equal("CPU usage", Label("c"));
    }

    [Fact]
    public void TrendPagesIncludeEveryLoadedSeriesAndDoNotInventMissingSamples()
    {
        using var page = new UsagePage();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var now = DateTimeOffset.UtcNow;
        var statistics = Enumerable.Range(1, 15).Reverse().Select(i =>
            new UsageStatistic("worker", $"batch.{i:00}", "ms", 1, i, i, i, i, i, now, now.AddMinutes(i))).ToArray();
        typeof(UsagePage).GetProperty("Statistics", flags)!.SetValue(page, statistics);
        var panels = typeof(UsagePage).GetMethod("BuildUsagePanels", flags)!.Invoke(page, null);
        var names = new List<string>();
        foreach (var size in new[] { 6, 6, 3 })
        {
            var selected = (IEnumerable)typeof(UsagePage).GetMethod("SelectTrends", flags)!.Invoke(page, [panels])!;
            var items = selected.Cast<object>().ToArray();
            Assert.Equal(size, items.Length);
            foreach (var item in items)
            {
                names.Add((string)item.GetType().GetProperty("Name")!.GetValue(item)!);
                Assert.Empty((IReadOnlyList<double>)item.GetType().GetProperty("ChartValues")!.GetValue(item)!);
            }
            typeof(UsagePage).GetMethod("MoveTrends", flags)!.Invoke(page, [1]);
        }
        Assert.Equal(statistics.Reverse().Select(statistic => statistic.Name), names);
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
