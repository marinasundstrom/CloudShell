using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Client;
using CloudShell.ControlPlane.Hosting;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ResourceModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CloudShell.Sample.Tests;

[Collection(SampleSmokeCollection.Name)]
public sealed class ScopedTemplateDeploymentTests : IAsyncLifetime
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private WebApplication app = null!;
    private readonly HttpClient http = new();
    private RemoteControlPlane destination = null!;
    private const string Orders = "application.container-app:orders";
    private const string Billing = "application.container-app:billing";
    private static readonly string First = "registry.example.test/api@sha256:" + new string('a', 64);
    private static readonly string Second = "registry.example.test/api@sha256:" + new string('b', 64);

    private LiveContainerRollout? live;

    public Task InitializeAsync() => Task.CompletedTask;

    private async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = root.FullName,
            EnvironmentName = "Development",
            Args = ["--hostBuilder:reloadConfigOnChange=false"]
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Enabled"] = "true",
            ["Authentication:Mode"] = "External",
            ["Authentication:DefaultScheme"] = "Deployment",
            ["Authentication:ChallengeScheme"] = "Deployment",
            ["CloudShell:EnvironmentAccess:TenantId"] = "acme",
            ["CloudShell:EnvironmentAccess:EnvironmentId"] = "test",
            ["CloudShell:EnvironmentAccess:Members:0:Issuer"] = "fixture",
            ["CloudShell:EnvironmentAccess:Members:0:Subject"] = "pipeline",
            ["CloudShell:EnvironmentAccess:Members:0:EnvironmentIds:0"] = "test",
            ["Persistence:Provider"] = "Sqlite",
            ["Persistence:ConnectionString"] = "Data Source=Data/deployment.db"
        });
        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, Pipeline>("Deployment", _ => { });
        var plane = builder.AddCloudShellControlPlane();
        plane.UseContainerApplicationResourceProvider();
        if (live is null) builder.Services.AddSingleton<IContainerApplicationRuntimeHandler, DeploymentTestRuntime>();
        else
        {
            plane.UseDockerHostResourceProvider();
            live.Configure(builder.Services);
        }
        plane.DefineResources(resources =>
        {
            resources.AddResourceGroup("orders", "Orders");
            resources.AddResourceGroup("billing", "Billing");
            live?.Declare(resources, "orders");
        });
        app = builder.Build();
        await app.UseCloudShellControlPlaneAsync();
        app.MapCloudShellControlPlane();
        await app.StartAsync();
        http.BaseAddress = new Uri(app.Urls.Single());
        http.DefaultRequestHeaders.Authorization = new("Bearer", "orders");
        destination = new RemoteControlPlane(http);
    }

    public async Task DisposeAsync()
    {
        http.Dispose();
        try { if (app is not null) await app.DisposeAsync(); }
        finally
        {
            if (live is not null) await live.DisposeAsync();
            root.Delete(true);
        }
    }

    private sealed class Pipeline(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var scope = Request.Headers.Authorization.ToString() switch
            {
                "Bearer orders" => "orders",
                "Bearer billing" => "billing",
                "Bearer creator" => "orders",
                _ => null
            };
            if (scope is null) return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, "pipeline", ClaimValueTypes.String, "fixture"),
                new Claim(CloudShellAuthorizationClaimTypes.ResourceGroup, scope),
                new Claim(CloudShellAuthorizationClaimTypes.Permission, CloudShellPermissions.ResourceGroups.Read),
                new Claim(CloudShellAuthorizationClaimTypes.Permission, CloudShellPermissions.Resources.Read),
                new Claim(CloudShellAuthorizationClaimTypes.Permission, CloudShellPermissions.Resources.Create)
            ], Scheme.Name);
            if (Request.Headers.Authorization != "Bearer creator")
                identity.AddClaim(new Claim(CloudShellAuthorizationClaimTypes.Permission, CloudShellPermissions.Resources.Manage));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    private static ResourceDefinition Container(string name, string image) =>
        new(name, "application.container-app", Attributes: new(new Dictionary<ResourceAttributeId, ResourceAttributeValue>
        {
            ["container.image"] = image
        }));

    private static ResourceTemplate Template(string group, params ResourceDefinition[] resources) =>
        new("Deploy", resources, "test", new Dictionary<string, string> { ["resourceGroup.id"] = group });

    private string Image(string id) => app.Services.GetRequiredService<ResourceGraphModel>().GetSnapshot()
        .Resources.Single(r => r.EffectiveResourceId == id).ResourceAttributes["container.image"].ToString()!;

    private async Task Denied(ResourceTemplate template)
    {
        using var response = await http.PostAsJsonAsync("api/control-plane/v1/resource-templates/apply",
            new ResourceTemplateApplyRequest(template));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<string> Apply(string group, string image, string mode, int expected,
        bool preview = false, string? reviewToken = null)
    {
        var bin = new DirectoryInfo(AppContext.BaseDirectory);
        var repository = bin.Parent!.Parent!.Parent!.Parent!;
        var cli = Path.Combine(repository.FullName, "CloudShell.Cli", "bin", bin.Parent.Name, bin.Name, "cloudshell.dll");
        Assert.True(File.Exists(cli), "Build the solution before running the CLI integration test.");
        var file = Path.Combine(root.FullName, "orders.yaml");
        await File.WriteAllTextAsync(file, $$"""
            name: Orders
            environmentId: test
            metadata:
              resourceGroup.id: {{group}}
            resources:
              - type: application.container-app
                name: orders
                image: {{image}}
            """);
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root.FullName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { cli, "template", preview ? "preview" : "apply", file, "--control-plane", http.BaseAddress!.AbsoluteUri,
                "--mode", mode, "--state-dir", root.FullName }
        };
        if (reviewToken is not null)
        {
            start.ArgumentList.Add("--review-token");
            start.ArgumentList.Add(reviewToken);
        }
        start.Environment["CLOUDSHELL_CONTROL_PLANE_TOKEN"] = "orders";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await process.WaitForExitAsync(timeout.Token); }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        var output = await stdout + await stderr;
        Assert.True(expected == process.ExitCode, output);
        if (preview) return output;
        if (expected == 0) Assert.Contains("Template applied.", output);
        else if (live is { Staged: true }) Assert.Contains("Template committed with errors.", output);
        return output;
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    public async Task CliSwitchesTrafficAndRollsBackUnreadyReplicas()
    {
        live = new LiveContainerRollout(staged: true);
        await live.StartAsync();
        await StartAsync();
        var first = await live.PublishAsync("first");
        var initial = await Apply("orders", first, "update-existing", 0);
        Assert.True(initial.Contains($"Serving revision: {first}"), initial);
        await live.AssertServingAsync(first, "first");
        var second = await live.PublishAsync("second");
        await Apply("orders", second, "update-existing", 0);
        await live.AssertServingAsync(second, "second");
        async Task RejectAsync(string broken)
        {
            var output = await Apply("orders", broken, "update-existing", 1);
            Assert.True(output.Contains($"Desired revision: {broken}"), output);
            Assert.True(output.Contains($"Serving revision: {second}"), output);
            Assert.Contains("Ready: yes", output);
            var observed = await destination.GetDeploymentRevisionAsync(Orders);
            Assert.Equal(broken, observed?.DesiredRevision);
            Assert.Equal(second, observed?.ServingRevision);
            Assert.True(observed!.Ready);
            Assert.NotNull(observed.ServingRevisionId);
            Assert.NotEqual(observed.DesiredRevisionId, observed.ServingRevisionId);
        }
        await live.AssertRollbackAsync(second, RejectAsync);
        await live.AssertRouteRestoredAsync(second, RejectAsync);
        http.DefaultRequestHeaders.Authorization = new("Bearer", "billing");
        Assert.Null(await destination.GetDeploymentRevisionAsync(Orders));
        http.DefaultRequestHeaders.Authorization = new("Bearer", "orders");
        Assert.Equal(ResourceHealthStatus.Healthy, (await destination.RefreshResourceHealthAsync(Orders))?.Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    public async Task CliPullsColdDigestsAndServesHealthyRevisions()
    {
        live = new LiveContainerRollout();
        await live.StartAsync();
        await StartAsync();
        var first = await live.PublishAsync("first");
        await Apply("orders", first, "update-existing", 0);
        await VerifyReadyAsync(first, "first");
        var replica = await live.ReplicaIdAsync();
        await Apply("orders", first, "create-or-update", 0);
        Assert.Equal(replica, await live.ReplicaIdAsync());
        var second = await live.PublishAsync("second");
        await Apply("billing", second, "update-existing", 1);
        await live.AssertColdAsync(second);
        Assert.Equal(replica, await live.ReplicaIdAsync());
        await VerifyReadyAsync(first, "first");
        await Apply("orders", second, "update-existing", 0);
        await VerifyReadyAsync(second, "second");

        async Task VerifyReadyAsync(string image, string version)
        {
            await live.AssertServingAsync(image, version);
            var revision = await destination.GetDeploymentRevisionAsync(Orders);
            Assert.Equal(image, revision?.DesiredRevision);
            Assert.Equal(image, revision?.ServingRevision);
            Assert.True(revision!.Ready);
            Assert.NotNull(revision.DesiredRevisionId);
            Assert.Equal(revision.DesiredRevisionId, revision.ServingRevisionId);
            var health = await destination.RefreshResourceHealthAsync(Orders);
            Assert.Equal(ResourceHealthStatus.Healthy, health?.Status);
            Assert.NotEmpty(health!.Checks);
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CliAppliesRetriesAndUpdatesOnlyInTheAuthorizedGroup()
    {
        await StartAsync();
        await Apply("billing", First, "create-only", 1);
        Assert.Empty(app.Services.GetRequiredService<ResourceGraphModel>().GetSnapshot().Resources);
        var output = await Apply("orders", First, "create-only", 0, preview: true);
        using var json = System.Text.Json.JsonDocument.Parse(output);
        Assert.Equal("Create", json.RootElement.GetProperty("changes")[0].GetProperty("kind").GetString());
        Assert.Empty(await destination.ListResourceRegistrationsAsync());
        await Apply("orders", First, "create-only", 0, reviewToken: json.RootElement.GetProperty("reviewToken").GetString());
        Assert.Equal(First, Image(Orders));
        await Apply("orders", First, "create-or-update", 0);
        await Apply("orders", Second, "update-existing", 0);
        await Apply("billing", First, "update-existing", 1);
        Assert.Equal(Second, Image(Orders));
        var runtime = Assert.IsType<DeploymentTestRuntime>(app.Services.GetRequiredService<IContainerApplicationRuntimeHandler>());
        Assert.Contains((Orders, Second), runtime.Images);
        Assert.All(runtime.Images, entry => Assert.Equal(Orders, entry.Id));
        var registration = Assert.Single(await destination.ListResourceRegistrationsAsync());
        Assert.Equal(Orders, registration.ResourceId);
        Assert.Equal("orders", registration.ResourceGroupId);
    }

    [Fact]
    public async Task PreviewChecksScopeAndModeWithoutPublishingAndRejectsStaleReviews()
    {
        await StartAsync();
        var request = new ResourceTemplateApplyRequest(Template("orders", Container("orders", First)));
        using var denied = await http.PostAsJsonAsync("api/control-plane/v1/resource-templates/preview",
            new ResourceTemplateApplyRequest(Template("billing", Container("billing", First))));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var invalid = await destination.PreviewResourceTemplateAsync(request with { Mode = ResourceDefinitionApplyMode.UpdateExisting });
        Assert.Null(invalid.ReviewToken);
        Assert.NotEmpty(invalid.Diagnostics);
        var preview = await destination.PreviewResourceTemplateAsync(request);
        Assert.Equal("test", preview.EnvironmentId);
        Assert.Equal("orders", preview.ResourceGroupId);
        Assert.Equal(ResourceTemplateChangeKind.Create, Assert.Single(preview.Changes).Kind);
        Assert.NotNull(preview.ReviewToken);
        Assert.Empty(await destination.ListResourceRegistrationsAsync());
        Assert.Empty(app.Services.GetRequiredService<ResourceGraphModel>().GetSnapshot().Resources);
        Assert.Empty(Assert.IsType<DeploymentTestRuntime>(app.Services.GetRequiredService<IContainerApplicationRuntimeHandler>()).Images);

        var reviewed = request with { ReviewToken = preview.ReviewToken };
        var update = request with { Template = Template("orders", Container("orders", Second)) };
        using var edited = await http.PostAsJsonAsync("api/control-plane/v1/resource-templates/apply",
            update with { ReviewToken = preview.ReviewToken });
        Assert.False(edited.IsSuccessStatusCode);
        Assert.True((await destination.ApplyResourceTemplateAsync(reviewed)).IsCommitted);
        using var stale = await http.PostAsJsonAsync("api/control-plane/v1/resource-templates/apply", reviewed);
        Assert.False(stale.IsSuccessStatusCode);
        Assert.Equal(ResourceTemplateChangeKind.Update, Assert.Single((await destination.PreviewResourceTemplateAsync(update)).Changes).Kind);
        Assert.Equal(First, Image(Orders));
    }

    [Fact]
    public async Task EntireBatchIsAuthorizedBeforeGraphOrRegistrationChanges()
    {
        await StartAsync();
        var orders = Template("orders", Container("orders", First));
        var billing = Template("billing", Container("billing", First));
        await Denied(orders with { EnvironmentId = "production" });
        await Denied(billing);
        await Denied(orders with { Metadata = null });
        Assert.Empty(app.Services.GetRequiredService<ResourceGraphModel>().GetSnapshot().Resources);
        var created = await destination.ApplyResourceTemplateAsync(orders);
        Assert.True(created.IsCommitted, string.Join(", ", created.Diagnostics.Select(d => d.Message)));
        Assert.Equal("orders", (await destination.GetResourceRegistrationAsync(Orders))!.ResourceGroupId);
        http.DefaultRequestHeaders.Authorization = new("Bearer", "billing");
        Assert.True((await destination.ApplyResourceTemplateAsync(billing)).IsCommitted);
        http.DefaultRequestHeaders.Authorization = new("Bearer", "orders");
        await Denied(Template("orders", Container("orders", Second), Container("billing", Second)));
        http.DefaultRequestHeaders.Authorization = new("Bearer", "creator");
        await Denied(Template("orders", Container("orders", Second)));
        Assert.Equal(First, Image(Orders));
        Assert.Equal(First, Image(Billing));
        Assert.Null(await destination.GetResourceRegistrationAsync(Billing));
    }
}
