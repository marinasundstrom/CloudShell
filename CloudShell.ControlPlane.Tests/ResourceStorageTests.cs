using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.Shell;
using CloudShell.ControlPlane.Providers;
using CloudShell.ResourceModel;
using CloudShell.ControlPlane.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace CloudShell.ControlPlane.Tests;

public sealed class ResourceStorageTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    private WebApplicationBuilder Create(string? tenant, string environment, Action<Microsoft.Extensions.Configuration.IConfiguration>? configure = null)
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
        configure?.Invoke(config);
        builder.AddCloudShellControlPlane();
        return builder;
    }

    [Fact]
    public void PreparationRejectsRelativeCommandsAndTenantlessTenantHooks()
    {
        Assert.Throws<InvalidOperationException>(() => Create("alpha", "test",
            c => c["CloudShell:ResourceStorage:Preparation:EnvironmentScript"] = "run.sh"));
        Assert.Throws<InvalidOperationException>(() => Create(null, "test",
            c => c["CloudShell:ResourceStorage:Preparation:TenantScript"] = typeof(ResourceStorageTests).Assembly.Location));
    }

    private string Script(string name, string body)
    {
        var path = Path.Combine(root.FullName, name);
        File.WriteAllText(path, "#!/bin/sh\nset -eu\n" + body + "\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return path;
    }

    [Fact, Trait("Category", "Integration")]
    public async Task PreparationRunsInScopeOrderBeforeMountChecksOnEveryStartup()
    {
        if (OperatingSystem.IsWindows()) return;
        var first = Script("tenant setup", """
            test -z "${USER-}"
            test -z "${CLOUDSHELL_ENVIRONMENT_ID-}"
            test "$CLOUDSHELL_TENANT_ID" = alpha
            mkdir -p "$CLOUDSHELL_FILES_ROOT/$CLOUDSHELL_PARTITION"
            echo "$CLOUDSHELL_PHASE" >> phases
            """);
        var second = Script("environment setup", """
            test "$CLOUDSHELL_ENVIRONMENT_ID" = test
            test -d "$CLOUDSHELL_FILES_ROOT/$(dirname "$CLOUDSHELL_PARTITION")"
            mkdir -p -m 700 "$CLOUDSHELL_FILES_ROOT/$CLOUDSHELL_PARTITION"
            echo share > "$CLOUDSHELL_FILES_ROOT/.cloudshell-root-id"
            echo "$CLOUDSHELL_PHASE" >> phases
            """);
        for (var i = 0; i < 2; i++)
        {
            await using var app = Create("alpha", "test", c =>
            {
                c["CloudShell:ResourceStorage:Preparation:TenantScript"] = first;
                c["CloudShell:ResourceStorage:Preparation:EnvironmentScript"] = second;
                c["CloudShell:ResourceStorage:FilesRootId"] = "share";
            }).Build();
            app.Services.GetRequiredService<IResourceStorage>().GetFileDirectory("exports");
        }
        Assert.Equal(["tenant", "environment", "tenant", "environment"], File.ReadAllLines(Path.Combine(root.FullName, "phases")));
    }

    [Fact, Trait("Category", "Integration")]
    public void PreparationFailureStopsStartupWithoutForwardingScriptOutput()
    {
        if (OperatingSystem.IsWindows()) return;
        const string prefix = "CloudShell:ResourceStorage:Preparation:";
        var error = Assert.Throws<InvalidOperationException>(() => Create("alpha", "test", c =>
        {
            c[prefix + "TenantScript"] = Script("fail", "echo private >&2; exit 1");
            c[prefix + "EnvironmentScript"] = Script("later", "touch unexpected");
        }));
        Assert.DoesNotContain("private", error.ToString());
        Assert.False(File.Exists(Path.Combine(root.FullName, "unexpected")));
        Assert.Throws<TimeoutException>(() => Create(null, "test", c =>
        {
            c[prefix + "EnvironmentScript"] = Script("slow", "sleep 20");
            c[prefix + "TimeoutSeconds"] = "1";
        }));
    }

    [Fact]
    public async Task PrivateAssignmentsAreCheckedOnEveryLookup()
    {
        if (OperatingSystem.IsWindows()) return;
        Assert.Throws<IOException>(() => Create("team", "test",
            c => c["CloudShell:ResourceStorage:FilesRootId"] = "primary"));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "mounted")));
        await using var app = Create("team", "test").Build();
        var storage = app.Services.GetRequiredService<IResourceStorage>();
        var path = storage.GetFileDirectory("exports");
        File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.GroupRead);
        Assert.Throws<InvalidOperationException>(() => storage.FindFileDirectory("exports"));
        var mount = Path.Combine(root.FullName, "mounted");
        Directory.Move(mount, mount + "-other");
        Directory.CreateSymbolicLink(mount, mount + "-other");
        Assert.Throws<InvalidOperationException>(() => storage.GetFileDirectory("exports"));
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
    public async Task ProvidersUseScopedStateAndVolumesWithoutTrustingTemplateLocations()
    {
        var builder = Create("team", "test");
        builder.Services.AddBuiltInResourceModelProviderTypes();
        builder.Services.AddConfigurationStoreResourceType(o => o.DefinitionsDirectory = root.FullName);
        builder.Services.AddDirectoryLocalVolumeProvisioner(root.FullName);
        await using var app = builder.Build();
        var storage = app.Services.GetRequiredService<IResourceStorage>();
        Assert.Equal(storage.GetStateDirectory("configuration"),
            app.Services.GetRequiredService<ConfigurationStoreRuntimeOptions>().DefinitionsDirectory);
        Assert.Equal(storage.GetStateDirectory("vaults"),
            app.Services.GetRequiredService<SecretsVaultRuntimeOptions>().DefinitionsDirectory);
        Assert.Equal(storage.GetStateDirectory("devices"),
            app.Services.GetRequiredService<DeviceRegistryRuntimeOptions>().DefinitionsDirectory);
        Assert.Equal(storage.GetStateDirectory("brokers"),
            app.Services.GetRequiredService<EventBrokerRuntimeOptions>().DefinitionsDirectory);

        var graph = new ResourceGraphBuilder();
        graph.AddLocalStorage("storage", root.FullName).AddVolume("data", subPath: "orders");
        var resolver = new ResourceResolver([StorageResourceTypeProvider.ClassDefinition],
            [new StorageResourceTypeProvider().TypeDefinition, new CloudShellVolumeResourceTypeProvider().TypeDefinition]);
        var resources = graph.BuildGraph().Resources.Select(state => resolver.Resolve(state)).ToArray();
        var volume = resources.Single(resource => resource.Name == "data");
        var key = volume.EffectiveResourceId.ToUpperInvariant();
        Assert.Null(storage.FindFileDirectory("volumes", key));
        var path = await FileSystemVolumeMountResolver.ResolveSourceAsync(volume, resources, root.FullName, null,
            default, storage);
        Assert.Equal(storage.FindFileDirectory("volumes", key), path);
        Assert.StartsWith(Path.Combine(root.FullName, "mounted"), path);
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "orders")));
        Assert.Equal(storage.GetStateDirectory("materialized-apps", volume.EffectiveResourceId),
            new ApplicationArtifactFolderResolver(storage).GetArtifactFolder(volume));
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
