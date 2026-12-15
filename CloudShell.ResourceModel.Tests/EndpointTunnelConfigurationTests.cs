using CloudShell.ControlPlane.Providers;

namespace CloudShell.ResourceModel.Tests;

public sealed class EndpointTunnelConfigurationTests
{
    [Fact]
    public void RestrictedTemporaryIsDefaultAndExplicitPolicyOverridesLegacy()
    {
        Assert.Equal(new(), EndpointTunnelConfiguration.FromAttributes(new Dictionary<string, string>()));
        Assert.Equal("restricted", EndpointTunnelConfiguration.FromAttributes(new Dictionary<string, string>
        { ["devTunnel.allowAnonymous"] = "true", ["tunnel.access"] = "restricted" }).Access);
    }

    [Theory]
    [InlineData("temporary", "id", "restricted")]
    [InlineData("reserved", null, "restricted")]
    [InlineData("reserved", "--help", "restricted")]
    [InlineData("reserved", "https://example.com", "restricted")]
    [InlineData("invalid", null, "restricted")]
    [InlineData("temporary", null, "invalid")]
    public void InvalidIntentIsRejected(string mode, string? id, string access) =>
        Assert.NotNull(new EndpointTunnelConfiguration(mode, id, access).Validate());

    [Fact]
    public void ReservedPortAndAccessMustMatchWithoutChangingReservation()
    {
        const string restricted = "{\"accessControl\":{\"entries\":[]}}";
        const string publicTunnel = "{\"accessControl\":{\"entries\":[{\"type\":\"anonymous\",\"scopes\":[\"connect\"]}]}}";
        const string ports = "[{\"portNumber\":5000,\"protocol\":\"http\"}]";
        var target = new Uri("http://localhost:5000/");
        DevTunnelCliRuntime.ValidateReservation(restricted, ports, target, "restricted");
        DevTunnelCliRuntime.ValidateReservation(publicTunnel, ports, target, "public");
        Assert.Throws<InvalidOperationException>(() => DevTunnelCliRuntime.ValidateReservation(publicTunnel, ports, target, "restricted"));
        Assert.Throws<InvalidOperationException>(() => DevTunnelCliRuntime.ValidateReservation(restricted, ports, target, "public"));
        Assert.Throws<InvalidOperationException>(() => DevTunnelCliRuntime.ValidateReservation(restricted, "[]", target, "restricted"));
        Assert.Throws<InvalidOperationException>(() => DevTunnelCliRuntime.ValidateReservation(restricted, ports, new Uri("http://localhost:5001/"), "restricted"));
        Assert.Throws<InvalidOperationException>(() => DevTunnelCliRuntime.ValidateReservation(restricted, ports, new Uri("https://localhost:5000/"), "restricted"));
    }

    [Fact]
    public void CloudShellSelectsOnlyActualBoundLoopbackAddress()
    {
        Assert.Equal(new Uri("http://localhost:5000"), CloudShellWebUiTunnelTarget.SelectBoundAddress(["http://localhost:5000"]));
        Assert.Throws<InvalidOperationException>(() => CloudShellWebUiTunnelTarget.SelectBoundAddress(["http://0.0.0.0:5000"]));
        Assert.Throws<InvalidOperationException>(() => CloudShellWebUiTunnelTarget.SelectBoundAddress(["http://localhost:5000", "https://localhost:5001"]));
        Assert.Throws<InvalidOperationException>(() => CloudShellWebUiTunnelTarget.SelectBoundAddress(["http://localhost:5000"], "http://localhost:6000"));
        Assert.Equal(new Uri("https://localhost:5001"), CloudShellWebUiTunnelTarget.SelectBoundAddress(
            ["http://localhost:5000", "https://localhost:5001"], "https://localhost:5001"));
    }

    [Fact]
    public void CloudShellTargetRequiresLiveHostReadiness()
    {
        var state = new CloudShellWebUiTunnelTarget();
        var address = new Uri("http://localhost:5000/");
        Assert.False(state.IsAvailable(address));
        state.Activate(address);
        Assert.True(state.IsAvailable(address));
        Assert.False(state.IsAvailable(new Uri("http://localhost:5001/")));
        state.Deactivate();
        Assert.False(state.IsAvailable(address));
    }

    [Fact]
    public void BuilderCanSwitchBackFromReservedAndPublic()
    {
        var provider = new ResourceGraphBuilder().AddDevTunnels("sharing")
            .WithReservedUrl("my-tunnel.euw").WithPublicAccess().WithTemporaryUrl().WithRestrictedAccess();
        provider.AttributeValues["tunnel.urlMode"].TryGetScalarString(out var mode);
        Assert.Equal("temporary", mode);
        provider.AttributeValues["tunnel.access"].TryGetScalarString(out var access);
        Assert.Equal("restricted", access);
        Assert.False(provider.AttributeValues.ContainsKey("tunnel.reservationId"));
    }
}
