using CloudShell.SplitHosting.UI;
using CloudShell.Abstractions.Hosting;
using CloudShell.ControlPlane.Client;
using CloudShell.Hosting;
using CloudShell.Hosting.Components;
using CloudShell.Hosting.ResourceManager;
using CloudShell.Hosting.Shell;

var builder = CloudShellApplication.CreateBuilder(args);

var routed = builder.Configuration.GetSection("CloudShell").GetChildren()
    .Any(section => section.Key.Equals("EnvironmentRoutes", StringComparison.OrdinalIgnoreCase));
if (routed)
    builder.AddEnvironmentHosting();
else
    builder.Services.AddRemoteControlPlane(options =>
        builder.Configuration.GetSection(RemoteControlPlaneOptions.SectionName).Bind(options));

builder
    .AddCloudShellUi()
    .AddExtension(new ResourceManagerExtension(includeSettings: false))
    .AddExtension<TelemetryExtension>()
    .AddExtension<UsageExtension>();

var app = builder.Build();

if (routed)
    app.UseEnvironmentOrigins();
await app.UseCloudShellUiAsync();
var ui = app.MapCloudShellUi<App>();
if (routed)
    ui.RequireAuthorization();

app.Run();
