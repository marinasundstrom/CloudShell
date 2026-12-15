using CloudShell.ControlPlane.Providers;

namespace CloudShell.ResourceModel.Tests;

public sealed class DevTunnelRuntimeTests
{
    [Theory]
    [InlineData("Connect via browser: https://abc-5000.eun1.devtunnels.ms", true)]
    [InlineData("Connect via browser: https://abc-5001.eun1.devtunnels.ms", false)]
    [InlineData("Connect via browser: https://abc-5000.eun1.devtunnels.ms:5000", false)]
    [InlineData("Connect via browser: https://abc-5000.evil.example", false)]
    [InlineData("Connect via browser: https://abc-5000-inspect.eun1.devtunnels.ms", false)]
    [InlineData("Connect via browser: https://abc-5000.eun1.devtunnels.ms/?token=secret", false)]
    [InlineData("Inspect network activity: https://abc-5000-inspect.eun1.devtunnels.ms", false)]
    public void ParsesCurrentCliBrowserAddressOnlyForRequestedPort(string line, bool valid)
    {
        Assert.Equal(valid, DevTunnelCliRuntime.ParsePublicAddress(line, 5000) is not null);
    }

    [Fact]
    public void ParsesOnlyExpectedForwardingOrigin()
    {
        Assert.Equal("https://abc-5000.euw.devtunnels.ms/",
            DevTunnelCliRuntime.ParsePublicAddress("Hosting port 5000 at https://abc-5000.euw.devtunnels.ms/", 5000)?.AbsoluteUri);
        Assert.Null(DevTunnelCliRuntime.ParsePublicAddress("Hosting port 5001 at https://abc-5001.euw.devtunnels.ms/", 5000));
        Assert.Null(DevTunnelCliRuntime.ParsePublicAddress("Hosting port 5000 at https://evil.example/", 5000));
        Assert.Null(DevTunnelCliRuntime.ParsePublicAddress("Hosting port 5000 at https://user:secret@abc.devtunnels.ms/", 5000));
        Assert.Null(DevTunnelCliRuntime.ParsePublicAddress("Hosting port 5000 at https://abc.devtunnels.ms/?token=secret", 5000));
        Assert.Null(DevTunnelCliRuntime.ParsePublicAddress("Log in at https://login.example/", 5000));
    }

    [Fact]
    public void PrefersHostnameForwardingAddressAndNeverReturnsInspector()
    {
        Assert.Equal("https://abc-5000.euw.devtunnels.ms/",
            DevTunnelCliRuntime.ParsePublicAddress(
                "Hosting port 5000 at https://abc.euw.devtunnels.ms:5000/, https://abc-5000.euw.devtunnels.ms/ and inspect it at https://abc-5000-inspect.euw.devtunnels.ms/", 5000)?.AbsoluteUri);
        Assert.Null(DevTunnelCliRuntime.ParsePublicAddress(
            "Hosting port 5000 at https://abc-5000-inspect.euw.devtunnels.ms/", 5000));
        Assert.Null(DevTunnelCliRuntime.ParsePublicAddress(
            "Hosting port 5000 at https://abc.euw.devtunnels.ms/private", 5000));
        Assert.Null(DevTunnelCliRuntime.ParsePublicAddress(
            "Hosting port 5000 at https://evil.example/, https://abc.euw.devtunnels.ms/", 5000));
    }

    [Theory]
    [InlineData("http://example.com:5000/")]
    [InlineData("http://localhost:5000/private")]
    [InlineData("tcp://localhost:5000/")]
    [InlineData("http://localhost:5000/?token=secret")]
    public void RejectsTargetsTheLocalCliCannotForward(string target) =>
        Assert.Throws<InvalidOperationException>(() => DevTunnelCliRuntime.ValidateTarget(new Uri(target)));

    [Fact]
    public async Task MissingExecutableReturnsSanitizedSetupDiagnostic()
    {
        var runtime = new DevTunnelCliRuntime(new() { ExecutablePath = "/missing/cloudshell-devtunnel-secret" });
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runtime.StartAsync(new Uri("http://localhost:5000/"), false, default).AsTask());
        Assert.Contains("devtunnel user login", exception.Message);
        Assert.DoesNotContain("secret", exception.Message);
    }

    [Fact]
    public void BuilderConnectsProviderNetworkTargetAndDiscoveryWithoutAnonymousDefault()
    {
        var graph = new ResourceGraphBuilder();
        var provider = graph.AddDevTunnels("sharing");
        var network = graph.AddVirtualNetwork("remote");
        var target = new JavaScriptAppResourceDefinitionBuilder("api");
        var exposure = network.ExposeEndpoint("public-api", target, "http", provider);
        var consumer = new JavaScriptAppResourceDefinitionBuilder("consumer");
        consumer.WithEndpointReference(exposure, "remote-api");
        Assert.False(provider.AttributeValues.ContainsKey(DevTunnelResourceTypeProvider.Attributes.AllowAnonymous));
        var mapping = Assert.Single(new ResourceAttributeValueMap(network.AttributeValues)
            .GetObject<NetworkingEndpointMappingValue[]>(VirtualNetworkResourceTypeProvider.Attributes.EndpointMappings)!);
        Assert.Equal(provider.EffectiveResourceId, mapping.Provider?.Value);
        Assert.Equal(target.EffectiveResourceId, mapping.Target.Resource.Value);
        Assert.Equal(exposure.MappingId, mapping.Id);
    }
}
