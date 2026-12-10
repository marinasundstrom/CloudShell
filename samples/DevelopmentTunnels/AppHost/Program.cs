using CloudShell.ControlPlane.ResourceModel;
using CloudShell.AppHost.Launcher;
using CloudShell.ControlPlane.Providers;

var app = CloudShellDistributedApplication.CreateBuilder("development-tunnels", args);
var websiteProject = app.ResolvePath("..", "Website", "CloudShell.DevelopmentTunnels.Website.csproj");
app.DefineResources(resources =>
{
    var website = resources.AddDotnetProject("website", websiteProject)
        .UseLaunchSettings(false)
        .WithHotReload(false)
        .WithArguments("--urls http://localhost:5281")
        .WithHttpEndpoint(host: "localhost", port: 5281)
        .WithAutoStart(false);
    var secondary = resources.AddDotnetProject("secondary", websiteProject)
        .UseLaunchSettings(false)
        .WithHotReload(false)
        .WithArguments("--urls http://localhost:5283")
        .WithHttpEndpoint(host: "localhost", port: 5283)
        .WithAutoStart(false);
    var network = resources.AddDevTunnels("remote-access");
    if (bool.TryParse(app.Configuration["DevelopmentTunnels:AllowAnonymous"], out var allowAnonymous) && allowAnonymous)
        network.WithAnonymousAccess();
    var exposure = network.ExposeEndpoint(website, "http");
    network.ExposeEndpoint(secondary, "http", "secondary");
    resources.AddDotnetProject("consumer", websiteProject)
        .UseLaunchSettings(false)
        .WithHotReload(false)
        .WithArguments("--urls http://localhost:5282")
        .WithHttpEndpoint(host: "localhost", port: 5282)
        .WithEndpointReference(exposure, "remote-website")
        .WithAutoStart(false);
});
return await app.LaunchAsync();
