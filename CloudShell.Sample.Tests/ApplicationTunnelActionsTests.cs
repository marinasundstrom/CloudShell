using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers.UI.Shared;
namespace CloudShell.Sample.Tests;

public sealed class ApplicationTunnelActionsTests
{
    private static Resource Make(string id, string type) => new(id, id, "Application", "app", "local", null, [], "1", DateTimeOffset.UtcNow, [], TypeId: type);
    [Fact]
    public void SavedTunnelSuppressesOnlyItsEndpointWithoutRuntimeObservation()
    {
        var app = Make("app:one", "application.dotnet-app") with { Endpoints = [new("web", "http"), new("other", "https"), new("db", "tcp")] };
        var provider = Make("sharing", "cloudshell.networking.devTunnel");
        var network = Make("network", "cloudshell.virtualNetwork") with { EndpointMappings =
            [new("mapping", "mapping", new("network", "public"), new(app.Id, "web"), "network", provider.Id)] };
        Assert.Equal(["other"], ApplicationTunnelActions.UnconfiguredEndpoints(app, [provider, network]).Select(e => e.Name));
        Assert.Equal(2, ApplicationTunnelActions.UnconfiguredEndpoints(app, []).Count);

    }
}
