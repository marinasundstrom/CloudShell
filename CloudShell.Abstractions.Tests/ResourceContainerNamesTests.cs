using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceContainerNamesTests
{
    [Fact]
    public void NamesAreReadableScopedAndStable()
    {
        var name = ResourceContainerNames.Create("opaque-id", "Orders API", "Production", "server", instanceId: "tenant-a");
        Assert.StartsWith("cloudshell-production-orders-api-", name);
        Assert.EndsWith("-server", name);
        Assert.Equal(name, ResourceContainerNames.Create("opaque-id", "Orders API", "Production", "server", instanceId: "tenant-a"));
        Assert.NotEqual(name, ResourceContainerNames.Create("opaque-id", "Orders API", "Production", "server", instanceId: "tenant-b"));
        Assert.NotEqual(name, ResourceContainerNames.Create("other-id", "Orders API", "Production", "server", instanceId: "tenant-a"));
    }

    [Theory]
    [InlineData(63)]
    [InlineData(100)]
    public void ProviderLengthLimitPreservesIdentityAndRole(int limit)
    {
        var name = ResourceContainerNames.Create("id", new string('x', 200), new string('y', 200), "replica-3", maxLength: limit);
        Assert.True(name.Length <= limit);
        Assert.Matches("^cloudshell-[a-z0-9-]+-[a-f0-9]{8}-replica-3$", name);
    }

    [Fact]
    public void InvalidRolesAndImpossibleLimitsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => ResourceContainerNames.Create("id", "name", "dev", "server/path"));
        Assert.Throws<ArgumentOutOfRangeException>(() => ResourceContainerNames.Create("id", "name", "dev", "server", maxLength: 20));
    }
}
