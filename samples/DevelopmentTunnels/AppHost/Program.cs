using CloudShell.ControlPlane.ResourceModel;
using CloudShell.AppHost.Launcher;
using CloudShell.ControlPlane.Providers;

var app = CloudShellDistributedApplication.CreateBuilder("development-tunnels", args);
var websiteProject = app.ResolvePath("..", "Website", "CloudShell.DevelopmentTunnels.Website.csproj");
app.DefineResources(resources =>
{
    var website = resources.AddDotnetProject("website", websiteProject)
        .UseLaunchSettings(false)
        .WithArguments("--urls http://localhost:5281")
        .WithHttpEndpoint(host: "localhost", port: 5281)
        .WithAutoStart(false);
    var provider = resources.AddDevTunnels("sharing");
    if (bool.TryParse(app.Configuration["DevelopmentTunnels:AllowAnonymous"], out var allowAnonymous) && allowAnonymous)
        provider.WithAnonymousAccess();
    var network = resources.AddVirtualNetwork("remote-access");
    var exposure = network.ExposeEndpoint("website-public", website, "http", provider);
    resources.AddDotnetProject("consumer", websiteProject)
        .UseLaunchSettings(false)
        .WithArguments("--urls http://localhost:5282")
        .WithHttpEndpoint(host: "localhost", port: 5282)
        .WithEndpointReference(exposure, "remote-website")
        .WithAutoStart(false);
});
return await app.LaunchAsync();
