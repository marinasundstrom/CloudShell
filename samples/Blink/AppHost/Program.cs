using CloudShell.AppHost.Launcher;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceModel;

var app = CloudShellDistributedApplication.CreateBuilder("blink", args);
var brokerProject = app.ResolvePath("..", "Broker", "Blink.Broker.csproj");
var serviceProject = app.ResolvePath("..", "Service", "Blink.Service.csproj");
app.DefineResources(resources =>
{
    var registry = resources.AddDeviceRegistry("blink-devices")
        .WithEndpoint(app.Configuration["BLINK_REGISTRY"] ?? "http://localhost:7280")
        .UseEnrollmentProfile(profile => profile.WithName("blink").AllowSubjectPrefix("blink/").RequireClaim("deviceType", "blink"));
    var broker = resources.AddDotnetProject("blink-broker", brokerProject)
        .UseLaunchSettings(false).WithHotReload(false);
    var tunnels = resources.AddDevTunnels("blink-remote");
    foreach (var (name, port) in new[] { ("blink-service", 7281), ("blink-service-two", 7282) })
    {
        var url = $"http://localhost:{port}";
        var service = resources.AddDotnetProject(name, serviceProject)
            .UseLaunchSettings(false).WithHotReload(false).WithAutoStart(false)
            .WithArguments($"--urls {url}").WithHttpEndpoint(host: "localhost", port: port)
            .WithEnvironmentVariable("BLINK_INSTANCE", name)
            .DependsOn(registry).DependsOn(broker);
        if (port == 7281) tunnels.ExposeEndpoint(service, "http");
    }
});
return await app.LaunchAsync();
