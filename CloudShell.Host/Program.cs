using CloudShell.Abstractions.Extensions;
using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Hosting;
using CloudShell.Hosting;
using CloudShell.Hosting.Components;
using CloudShell.Hosting.ResourceManager;
using CloudShell.Hosting.Shell;
using CloudShell.Host.Shell;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI;
using CloudShell.ControlPlane.ResourceModel;

if (args.Contains("--setup"))
{
    if (args.Length != 1)
    {
        Console.Error.WriteLine("Run --setup alone using host configuration.");
        Environment.ExitCode = 2;
        return;
    }
    try
    {
        var installation = new CloudShellInstallationSetup(WebApplication.CreateBuilder());
        if (!await CloudShell.Host.Setup.ServerSetup.RunAsync(installation)) return;
        args = [];
    }
    catch (Exception)
    {
        Console.Error.WriteLine("Setup unavailable. Check for an existing installation, incompatible host configuration or inaccessible local storage.");
        Environment.ExitCode = 1;
        return;
    }
}

if (args is ["--lifecycle-recovery"])
{
    var recovery = WebApplication.CreateBuilder();
    CloudShellInstallationSetup.Load(recovery);
    await CloudShellLifecycle.BuildRecoveryHost(recovery).RunAsync();
    return;
}

if (args.Any(arg => arg is "--create-tenant" or "--create-environment" or "--lifecycle-recovery"))
{
    if (args.Length != 1)
    {
        Console.Error.WriteLine("Run one creation command at a time using host configuration.");
        Environment.ExitCode = 2;
        return;
    }
    try
    {
        var admin = WebApplication.CreateBuilder();
        CloudShellInstallationSetup.Load(admin);
        if (args[0] == "--create-tenant") CloudShellLifecycle.CreateTenant(admin);
        else CloudShellLifecycle.CreateEnvironment(admin);
        Console.WriteLine("Registration complete.");
    }
    catch (Exception)
    {
        // Configuration and external process exceptions can contain private paths.
        Console.Error.WriteLine("Registration failed. Check host configuration, local state and provisioning logs.");
        Environment.ExitCode = 1;
    }
    return;
}

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration.GetValue<bool>("CloudShell:TenantSignup:Enabled"))
{
    var signup = new CloudShellInstallationSetup(builder);
    try
    {
        if (signup.SignupEnabled && !await CloudShell.Host.Setup.TenantSignupServer.RunAsync(args, signup)) return;
    }
    catch (Exception)
    {
        Console.Error.WriteLine("Signup unavailable. Check the installation, public origin, email delivery and storage settings.");
        Environment.ExitCode = 1;
        return;
    }
}
CloudShellInstallationSetup.Load(builder);

var configurationStoreServiceProjectPath = Path.GetFullPath(
    "../CloudShell.ConfigurationStoreService/CloudShell.ConfigurationStoreService.csproj",
    builder.Environment.ContentRootPath);
var secretsVaultServiceProjectPath = Path.GetFullPath(
    "../CloudShell.SecretsVaultService/CloudShell.SecretsVaultService.csproj",
    builder.Environment.ContentRootPath);
var eventBrokerServiceProjectPath = Path.GetFullPath(
    "../CloudShell.EventBrokerService/CloudShell.EventBrokerService.csproj",
    builder.Environment.ContentRootPath);
var repositoryRootPath = Path.GetFullPath("..", builder.Environment.ContentRootPath);
var hostRunApplicationResourceTypesEnabled =
    builder.Configuration.GetValue<bool>("ApplicationResources:HostRunResourceTypesEnabled");

var cloudShell = builder.AddCloudShellControlPlaneApplication(
    configureBuiltInResourceModelProviders: options =>
    {
        options.EnableHostRunApplicationResourceTypes =
            hostRunApplicationResourceTypesEnabled;
    },
    configureControlPlane: controlPlane =>
    {
        controlPlane.DefineResources(resources =>
        {
            resources
                .AddConfigurationStore("example")
                .WithDisplayName("Example Configuration");
        });
    });
builder.AddCloudShellUi(ui =>
{
    ui
        .AddExtension<ResourceManagerExtension>()
        .AddExtension<TelemetryExtension>()
        .AddExtension<UsageExtension>()
        .AddExtension<DevelopmentShellExtension>();
    ui.AddBuiltInProviderResourceManagerUi(options =>
    {
        options.EnableHostRunApplicationResourceTypes =
            hostRunApplicationResourceTypesEnabled;
    });
});

cloudShell
    .UseConfigurationStoreResourceProvider(runtime =>
    {
        runtime.ServiceProjectPath = configurationStoreServiceProjectPath;
        runtime.ServiceWorkingDirectory = repositoryRootPath;
        runtime.Settings.Add(new("SampleMessage", "Hello from CloudShell configuration"));
        runtime.Settings.Add(new("SampleMode", "Development"));
    })
    .UseSecretsVaultResourceProvider(runtime =>
    {
        runtime.ServiceProjectPath = secretsVaultServiceProjectPath;
        runtime.ServiceWorkingDirectory = repositoryRootPath;
    })
    .UseEventBrokerResourceProvider(runtime =>
    {
        runtime.ServiceProjectPath = eventBrokerServiceProjectPath;
        runtime.ServiceWorkingDirectory = repositoryRootPath;
    });

var app = builder.Build();

await app.UseCloudShellControlPlaneAsync();
app.MapTenantProvider();
await app.UseCloudShellUiAsync();
app.MapCloudShellControlPlane();
app.MapCloudShellRabbitMQCredentialApi();
app.MapCloudShellSqlServerCredentialApi();
app.MapCloudShellUi<App>();

app.Run();
