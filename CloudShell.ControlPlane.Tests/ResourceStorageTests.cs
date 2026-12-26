using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.Shell;
using CloudShell.ControlPlane.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace CloudShell.ControlPlane.Tests;

public sealed class ResourceStorageTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    private WebApplicationBuilder Create(string? tenant, string environment)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = root.FullName,
            Args = ["--hostBuilder:reloadConfigOnChange=false"]
        });
        var config = builder.Configuration;
        config["Authentication:Mode"] = "Secret";
        config["Authentication:Secret"] = Guid.NewGuid().ToString("N");
        config["CloudShell:ResourceStorage:Root"] = "local";
        config["CloudShell:ResourceStorage:FilesRoot"] = "mounted";
        if (tenant is null) config["CloudShell:EnvironmentId"] = environment;
        else
        {
            config["CloudShell:EnvironmentAccess:TenantId"] = tenant;
            config["CloudShell:EnvironmentAccess:EnvironmentId"] = environment;
            config["CloudShell:EnvironmentAccess:Members:0:Issuer"] = "directory";
            config["CloudShell:EnvironmentAccess:Members:0:Subject"] = "alice";
            config["CloudShell:EnvironmentAccess:Members:0:EnvironmentIds:0"] = environment;
        }
        builder.AddCloudShellControlPlane();
        return builder;
    }

    [Fact]
    public async Task AssignmentsAreStableAndCannotBeRedirectedByConfigurationReloadOrIds()
    {
        var paths = new HashSet<string>();
        foreach (var (tenant, env) in new (string?, string)[]
            { ("team", "test"), ("other", "test"), ("team", "prod"), (null, "test"), (null, "prod") })
        {
            var builder = Create(tenant, env);
            await using var app = builder.Build();
            var storage = app.Services.GetRequiredService<IResourceStorage>();
            var path = storage.GetFileDirectory("exports", "../../orders");
            Assert.StartsWith(Path.Combine(root.FullName, "mounted"), path);
            Assert.DoesNotContain("orders", path);
            Assert.True(paths.Add(path));
            Assert.True(Directory.Exists(path));
            var state = CloudShellDataDirectory.ResolveRoot(app.Configuration, app.Environment);
            Assert.StartsWith(Path.Combine(root.FullName, "local"), state);
            Assert.True(paths.Add(state));
            builder.Configuration["CloudShell:ResourceStorage:Root"] = "changed";
            builder.Configuration["CloudShell:EnvironmentAccess:TenantId"] = "changed";
            Assert.Equal(state, CloudShellDataDirectory.ResolveRoot(app.Configuration, app.Environment));
            Assert.Equal(path, storage.GetFileDirectory("exports", "../../orders"));
            Assert.Throws<ArgumentException>(() => storage.GetStateDirectory("../escape"));
            Assert.Throws<InvalidOperationException>(() =>
                CloudShellDataDirectory.ResolvePath("../escape", app.Configuration, app.Environment));
            Assert.Throws<InvalidOperationException>(() =>
                CloudShellDataDirectory.ResolvePath(root.FullName, app.Configuration, app.Environment));
        }
        await using var restarted = Create("team", "test").Build();
        Assert.Contains(restarted.Services.GetRequiredService<IResourceStorage>()
            .GetFileDirectory("exports", "../../orders"), paths);
    }

    [Fact]
    public async Task UserFilesAreScopedToOneAuthenticatedIssuerAndSubject()
    {
        await using var app = Create(null, "test").Build();
        var accessor = app.Services.GetRequiredService<IHttpContextAccessor>();
        async Task<string> Save(string issuer, string subject)
        {
            accessor.HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("sub", subject, ClaimValueTypes.String, issuer)], "test"))
            };
            await using var scope = app.Services.CreateAsyncScope();
            var files = scope.ServiceProvider.GetRequiredService<IUserStorage>();
            var settings = scope.ServiceProvider.GetRequiredService<ICloudShellControlPlaneUserSettingsProvider>();
            Assert.Null(await settings.GetSettingAsync("color"));
            await settings.SetSettingAsync("color", "blue");
            var directory = files.GetDirectory("settings");
            Assert.True(File.Exists(Path.Combine(directory, "environment-settings.json")));
            return directory;
        }
        var a = await Save("directory", "alice");
        Assert.NotEqual(a, await Save("other", "alice"));
        Assert.NotEqual(a, await Save("directory", "Alice"));
        accessor.HttpContext = null;
        await using var anonymous = app.Services.CreateAsyncScope();
        Assert.Throws<UnauthorizedAccessException>(() =>
            anonymous.ServiceProvider.GetRequiredService<IUserStorage>().GetDirectory("settings"));
    }

    [Fact]
    public async Task RedirectsBelowAllocationAreRejected()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var app = Create("team", "test").Build();
        var storage = app.Services.GetRequiredService<IResourceStorage>();
        var path = storage.GetFileDirectory("exports", "example");
        Directory.Delete(path);
        Directory.CreateSymbolicLink(path, root.CreateSubdirectory("elsewhere").FullName);
        Assert.Throws<InvalidOperationException>(() => storage.GetFileDirectory("exports", "example"));
    }

    public void Dispose() => root.Delete(true);
}
