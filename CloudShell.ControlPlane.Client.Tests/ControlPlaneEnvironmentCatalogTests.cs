using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Client.Tests;

public class ControlPlaneEnvironmentCatalogTests
{
    [Fact]
    public void LocalHostRequiresNoCatalogOrDefault()
    {
        var catalog = new ControlPlaneEnvironmentCatalog(new());
        Assert.Empty(catalog.Environments);
        Assert.Null(catalog.DefaultEnvironment);
    }

    [Fact]
    public void CatalogSnapshotsConfigurationAndPreservesProxyPath()
    {
        var entry = Entry("staging");
        var options = new ControlPlaneEnvironmentOptions { Environments = [entry] };
        var services = new ServiceCollection().AddControlPlaneEnvironmentCatalog(o => o.Environments = options.Environments);
        using var provider = services.BuildServiceProvider();
        entry.DisplayName = "Changed";
        options.Environments.Clear();
        var catalog = provider.GetRequiredService<ControlPlaneEnvironmentCatalog>();
        Assert.True(catalog.TryGet("STAGING", out var connection));
        Assert.Equal("Staging", connection!.DisplayName);
        Assert.Equal("https://example.test/control-plane/api/resources", new Uri(connection.BaseAddress, "api/resources").AbsoluteUri);
        Assert.Same(connection, catalog.DefaultEnvironment);
        Assert.False(catalog.TryGet("https://other.test", out _));
    }

    [Theory]
    [InlineData("file:///tmp/plane")]
    [InlineData("https://user:password@example.test")]
    [InlineData("https://example.test?token=secret")]
    [InlineData("https://example.test#fragment")]
    [InlineData("/relative")]
    public void RejectsUnsafeOrAmbiguousAddressesWithoutEchoingThem(string address)
    {
        var entry = Entry("staging");
        entry.BaseAddress = new Uri(address, UriKind.RelativeOrAbsolute);
        var error = Assert.Throws<ArgumentException>(() => new ControlPlaneEnvironmentCatalog(new() { Environments = [entry] }));
        Assert.DoesNotContain(address, error.Message);
    }

    [Fact]
    public void MultipleDestinationsRequireRegisteredDefaultAndUniqueIds()
    {
        var options = new ControlPlaneEnvironmentOptions { Environments = [Entry("staging"), Entry("production")] };
        Assert.Throws<ArgumentException>(() => new ControlPlaneEnvironmentCatalog(options));
        options.DefaultEnvironmentId = "missing";
        Assert.Throws<ArgumentException>(() => new ControlPlaneEnvironmentCatalog(options));
        options.DefaultEnvironmentId = "production";
        Assert.Equal("production", new ControlPlaneEnvironmentCatalog(options).DefaultEnvironment!.Id);
        options.Environments.Add(Entry("STAGING"));
        Assert.Throws<ArgumentException>(() => new ControlPlaneEnvironmentCatalog(options));
    }

    private static ControlPlaneEnvironmentEntry Entry(string id) => new()
    {
        Id = id, DisplayName = "Staging", BaseAddress = new Uri("https://example.test/control-plane"), ConnectionProfile = "corporate"
    };

    [Theory]
    [InlineData("", "Staging", "corporate")]
    [InlineData("../production", "Staging", "corporate")]
    [InlineData("staging", " ", "corporate")]
    [InlineData("staging", "Staging", "")]
    [InlineData("staging", "Staging", "profile/other")]
    public void RequiresValidIdentityNameAndProfile(string id, string name, string profile)
    {
        var entry = Entry(id);
        entry.DisplayName = name;
        entry.ConnectionProfile = profile;
        Assert.Throws<ArgumentException>(() => new ControlPlaneEnvironmentCatalog(new() { Environments = [entry] }));
    }
}
