using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.Hosting;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI.BlobStorage;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ResourceModel;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace CloudShell.BlobStorageService.Tests;

public sealed partial class BlobServiceTests
{
    private static string NewAddress()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
    }

    private async Task<WebApplication> StartManagedAsync(string id, Action<IConfiguration>? configure = null,
        System.Security.Cryptography.X509Certificates.X509Certificate2? certificate = null)
    {
        var address = certificate is null ? NewAddress() : NewAddress().Replace("http:", "https:");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = root.CreateSubdirectory(id).FullName,
            Args = ["--hostBuilder:reloadConfigOnChange=false"]
        });
        builder.WebHost.UseUrls(address);
        if (certificate is not null) builder.WebHost.ConfigureKestrel(k => k.ConfigureHttpsDefaults(h => h.ServerCertificate = certificate));
        builder.Logging.ClearProviders();
        var config = builder.Configuration;
        config["Authentication:Mode"] = "Secret";
        config["Authentication:Secret"] = Guid.NewGuid().ToString("N");
        config["Authentication:BuiltInAuthority:Enabled"] = "true";
        config["Authentication:BuiltInAuthority:Issuer"] = address;
        config["Authentication:BuiltInAuthority:Audience"] = id;
        config["Persistence:Provider"] = "Sqlite";
        config["Persistence:ConnectionString"] = "Data Source=Data/control-plane.db";
        config["CloudShell:BlobStorage:ManagedEndpoint"] = address;
        configure?.Invoke(config);
        builder.AddCloudShellControlPlane().UseBuiltInResourceModelProviders().DefineResources(resources =>
        {
            var group = resources.AddResourceGroup("team", "Team", "Team");
            var orders = resources.AddBlobContainer("orders", address).WithResourceGroup(group);
            resources.AddBlobContainer("external", "https://external.example.test");
            var reader = resources.AddJavaScriptApp("reader", "src/reader").WithReference(orders)
                .WithManagedBlobIdentity().WithAutoStart(false);
            orders.Allow(reader, BlobContainerResourceOperationPermissions.Read);
        });
        var app = builder.Build();
        await app.UseCloudShellControlPlaneAsync();
        app.MapCloudShellControlPlane();
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task ActiveStoreRejectsMissingAndReplacedMounts()
    {
        var mount = root.CreateSubdirectory("mounted");
        var marker = System.IO.Path.Combine(mount.FullName, ".cloudshell-root-id");
        File.WriteAllText(marker, "primary");
        host = await StartManagedAsync("local", config =>
        {
            config["CloudShell:ResourceStorage:FilesRoot"] = mount.FullName;
            config["CloudShell:ResourceStorage:FilesRootId"] = "primary";
        });
        await using var scope = host.Services.CreateAsyncScope();
        var connection = new LocalBlobStorageConnection(host.Configuration, scope.ServiceProvider);
        using var writer = connection.Connect("cloudshell.blob-container:orders", host.Urls.Single(),
            BlobContainerResourceOperationPermissions.Write)!;
        (await writer.PutAsync(Content, new StringContent("original"))).EnsureSuccessStatusCode();
        File.Delete(marker);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await writer.PutAsync(Content, new StringContent("lost"))).StatusCode);
        File.WriteAllText(marker, "other");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await writer.PutAsync(Content, new StringContent("wrong"))).StatusCode);
        Assert.Equal("original", File.ReadAllText(Assert.Single(mount.GetFiles("*.blob", SearchOption.AllDirectories)).FullName));
        File.WriteAllText(marker, "primary");
        (await writer.PutAsync(Content, new StringContent("restored"))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task ManagedContainerUsesProvisionedReaderAndRejectsOtherOperations()
    {
        host = await StartManagedAsync("local");
        var address = host.Urls.Single();
        await using var scope = host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var connection = new LocalBlobStorageConnection(host.Configuration, services);
        using var writer = connection.Connect("cloudshell.blob-container:orders", address,
            BlobContainerResourceOperationPermissions.Write)!;
        (await writer.PutAsync(Content, new StringContent("orders only"))).EnsureSuccessStatusCode();
        using var reader = new HttpClient { BaseAddress = new Uri(address) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await reader.GetAsync(Content)).StatusCode);
        var graph = services.GetRequiredService<ResourceGraphModel>();
        var resource = services.GetRequiredService<ResourceResolver>().Resolve(
            graph.GetSnapshot().Resources.Single(r => r.Name == "reader"));
        var resolver = ActivatorUtilities.CreateInstance<ProjectResourceIdentityEnvironmentResolver>(services);
        var env = await resolver.ResolveAsync(resource);
        using var response = await reader.PostAsync(env["CLOUDSHELL_IDENTITY_TOKEN_ENDPOINT"], new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = env["CLOUDSHELL_IDENTITY_CLIENT_ID"],
                ["client_secret"] = env["CLOUDSHELL_IDENTITY_CLIENT_SECRET"],
                ["scope"] = env["CLOUDSHELL_IDENTITY_SCOPE"]
            }));
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<JsonElement>();
        reader.DefaultRequestHeaders.Authorization = new("Bearer", token.GetProperty("access_token").GetString());
        Assert.Equal("orders only", await reader.GetStringAsync(Content));
        Assert.Equal(HttpStatusCode.NotFound, (await reader.PutAsync(Content, new StringContent("denied"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.DeleteAsync(Content)).StatusCode);
        using var other = connection.Connect("cloudshell.blob-container:external", address,
            BlobContainerResourceOperationPermissions.Read)!;
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Path.Replace("orders", "external"))).StatusCode);
    }
}
