using CloudShell.Abstractions.Logs;
using CloudShell.Hosting.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class LogSourceResourceFilterTests
{
    [Fact]
    public void ReplicaLogsAreVisibleForBothOwnerAndProducer()
    {
        var source = new LogSource("replica-logs", "Console", "Container", "Replica 1",
            LogSourceKind.Resource, ResourceId: "app:frontend", ProducerResourceId: "replica:one");

        Assert.True(LogSourceResourceFilter.Matches(source, "app:frontend"));
        Assert.True(LogSourceResourceFilter.Matches(source, "REPLICA:ONE"));
        Assert.False(LogSourceResourceFilter.Matches(source, "replica:two"));
        Assert.Equal(new[] { "app:frontend", "replica:one" }, LogSourceResourceFilter.GetResourceIds([source]));
    }

    [Fact]
    public void ResourceChoicesExcludeMissingIdsAndDeduplicateOwnersAndProducers()
    {
        var source = new LogSource("console", "Console", "Provider", "Application",
            LogSourceKind.Resource, ResourceId: "app:frontend", ProducerResourceId: "APP:FRONTEND");
        var unowned = source with { Id = "unowned", ResourceId = null, ProducerResourceId = " " };

        Assert.Equal(new[] { "app:frontend" }, LogSourceResourceFilter.GetResourceIds([source, unowned]));
    }
}
