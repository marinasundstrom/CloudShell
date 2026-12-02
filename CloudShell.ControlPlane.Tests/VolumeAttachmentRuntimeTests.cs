using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ResourceModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.Tests;

public sealed class VolumeAttachmentRuntimeTests
{
    [Theory]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LiveDocker_AttachesDataAndEnforcesReadOnly(bool readOnly)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var (original, volume) = Resources(readOnly);
        var state = original.State with
        {
            Attributes = new Dictionary<ResourceAttributeId, ResourceAttributeValue>(original.State.ResourceAttributeValues)
            { [ContainerApplicationResourceTypeProvider.Attributes.ContainerImage] = "nginx:alpine" }
        };
        var type = new ContainerApplicationResourceTypeProvider();
        var app = new ResourceResolver([ContainerApplicationResourceTypeProvider.ClassDefinition], [type.TypeDefinition],
            capabilityAttributeProviders: [new VolumeConsumerCapabilityProvider()]).Resolve(state);
        using var services = Services(root, app, volume);
        var resolver = services.GetRequiredService<IFileSystemVolumeMountResolver>();
        var runner = new ProcessLocalContainerApplicationCommandRunner(new ContainerHostCommandPlatform([], new CloudShell.Abstractions.ResourceManager.PathHostToolResolver()));
        var options = new LocalDockerContainerApplicationRuntimeOptions { NameScope = "attachment-test-" + Guid.NewGuid().ToString("N") };
        options.AddApplication(app.EffectiveResourceId, string.Empty,
            definition => definition.ContainerNetworkName = options.NameScope!);
        var runtime = new LocalDockerContainerApplicationRuntimeBridge(runner, Options.Create(options),
            new ConfigurationBuilder().Build(), volumeMountResolver: resolver);
        Assert.True(runtime.TryResolveDefinition(app, out var definition));
        var container = LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, 1);
        try
        {
            var mount = Assert.Single(await resolver.ResolveAsync(app));
            await File.WriteAllTextAsync(Path.Combine(mount.SourcePath, "probe"), "persisted");
            Assert.DoesNotContain(await runtime.ExecuteLifecycleAsync(app, ContainerApplicationResourceTypeProvider.Operations.Start),
                diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error);
            var read = await runner.RunAsync("docker", ["exec", container, "cat", "/data/probe"], default);
            Assert.Equal("persisted", read.Output.Trim());
            var write = await runner.RunAsync("docker", ["exec", container, "sh", "-c", "echo written > /data/write-probe"], default, throwOnError: false);
            Assert.Equal(!readOnly, write.ExitCode == 0);
            Assert.DoesNotContain(await runtime.ExecuteLifecycleAsync(app, ContainerApplicationResourceTypeProvider.Operations.Stop),
                diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error);
            Assert.Equal("persisted", await File.ReadAllTextAsync(Path.Combine(mount.SourcePath, "probe")));
        }
        finally
        {
            await runner.RunAsync("docker", ["rm", "-f", container], default, throwOnError: false);
            await runner.RunAsync("docker", ["network", "rm", definition.ContainerNetworkName], default, throwOnError: false);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContainerStart_AttachesProvisionedVolumeAndPreservesReadOnly(bool readOnly)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var (app, volume) = Resources(readOnly);
            using var services = Services(root, app, volume);
            var resolver = services.GetRequiredService<IFileSystemVolumeMountResolver>();
            var mount = Assert.Single(await resolver.ResolveAsync(app));
            Assert.True(Directory.Exists(mount.SourcePath));
            var runner = new Runner();
            var runtime = new LocalDockerContainerApplicationRuntimeBridge(runner,
                Options.Create(new LocalDockerContainerApplicationRuntimeOptions()),
                new ConfigurationBuilder().Build(), volumeMountResolver: resolver);
            var diagnostics = await runtime.ExecuteLifecycleAsync(app, ContainerApplicationResourceTypeProvider.Operations.Start);
            Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error);
            var run = Assert.Single(runner.Commands, arguments => arguments[0] == "run");
            Assert.Contains("--mount", run);
            Assert.Contains(mount.DockerMountArgument, run);
            Assert.Equal(readOnly, mount.DockerMountArgument.EndsWith(",readonly"));
            await File.WriteAllTextAsync(Path.Combine(mount.SourcePath, "retained"), "data");
            await runtime.ExecuteLifecycleAsync(app, ContainerApplicationResourceTypeProvider.Operations.Stop);
            Assert.True(File.Exists(Path.Combine(mount.SourcePath, "retained")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ContainerStart_WithoutAttachmentAdapterFailsBeforeAnyCommand()
    {
        var (app, _) = Resources(false);
        var runner = new Runner();
        var runtime = new LocalDockerContainerApplicationRuntimeBridge(runner,
            Options.Create(new LocalDockerContainerApplicationRuntimeOptions()), new ConfigurationBuilder().Build());
        Assert.Contains(await runtime.ExecuteLifecycleAsync(app, ContainerApplicationResourceTypeProvider.Operations.Restart),
            diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error);
        Assert.Empty(runner.Commands);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("relative")]
    [InlineData("/data/../etc")]
    [InlineData("/data,readonly")]
    public async Task Resolver_RejectsInvalidTargets(string target)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var (app, volume) = Resources(false, target);
        using var services = Services(root, app, volume);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await services.GetRequiredService<IFileSystemVolumeMountResolver>().ResolveAsync(app));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task Resolver_RejectsRemoteHostBeforeProvisioning()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var (app, volume) = Resources(false);
        using var services = Services(root, app, volume, new RemoteHost());
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await services.GetRequiredService<IFileSystemVolumeMountResolver>().ResolveAsync(app));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task ManagedVolume_RejectsEscapingSubpathAndRequiresProvisionedDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var graph = new ResourceGraphBuilder();
            var storage = graph.AddLocalStorage("storage", root);
            var volume = storage.AddVolume("data", subPath: "../escape");
            var resolver = new ResourceResolver([StorageResourceTypeProvider.ClassDefinition],
                [new StorageResourceTypeProvider().TypeDefinition, new CloudShellVolumeResourceTypeProvider().TypeDefinition]);
            var states = graph.BuildGraph().Resources;
            var resources = states.Select(state => resolver.Resolve(state)).ToArray();
            var resolvedVolume = resources.Single(resource => resource.Type.TypeId == CloudShellVolumeResourceTypeProvider.ResourceTypeId);
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await FileSystemVolumeMountResolver.ResolveSourceAsync(
                resolvedVolume, resources, root, null, default));
        }
        finally { Directory.Delete(root, true); }
    }

    private static ServiceProvider Services(string root, Resource app, Resource volume, IContainerHostCommandPlatform? host = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new Environment(root));
        if (host is not null) services.AddSingleton(host);
        services.AddContainerApplicationResourceType();
        services.AddDirectoryLocalVolumeProvisioner(root);
        services.AddInMemoryResourceModelGraph([app.State, volume.State]);
        services.AddResourceModelGraphServices();
        services.AddFileSystemVolumeMountResolver();
        return services.BuildServiceProvider();
    }

    private static (Resource App, Resource Volume) Resources(bool readOnly, string target = "/data")
    {
        var appProvider = new ContainerApplicationResourceTypeProvider();
        var volumeProvider = new LocalVolumeResourceTypeProvider();
        var resolver = new ResourceResolver([ContainerApplicationResourceTypeProvider.ClassDefinition, LocalVolumeResourceTypeProvider.ClassDefinition],
            [appProvider.TypeDefinition, volumeProvider.TypeDefinition], capabilityAttributeProviders: [new VolumeConsumerCapabilityProvider()]);
        var volume = resolver.Resolve(new ResourceState("data", volumeProvider.TypeId, ResourceId: "storage.volume:data"));
        var app = resolver.Resolve(new ResourceState("app", appProvider.TypeId, ResourceId: "application.container-app:app",
            Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
            {
                [ContainerApplicationResourceTypeProvider.Attributes.ContainerImage] = "test/image:1",
                [ResourceAttributeId.Create(VolumeConsumerCapabilityProvider.CapabilityIdValue.ToString())] =
                    ResourceAttributeValue.FromObject(new VolumeConsumerDefinition([new(volume.EffectiveResourceId, target, readOnly)]))
            }));
        return (app, volume);
    }

    private sealed class Environment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class RemoteHost : IContainerHostCommandPlatform
    {
        public ContainerHostCommandPlan CreatePlan() => new(null, "docker", null)
        { Connectivity = new("remote.example", null) };
    }

    private sealed class Runner : ILocalContainerApplicationCommandRunner
    {
        public List<IReadOnlyList<string>> Commands { get; } = [];
        public LocalContainerApplicationCommandResult Run(string fileName, IReadOnlyList<string> arguments, bool throwOnError = true, TimeSpan? timeout = null, string? workingDirectory = null)
        { Commands.Add(arguments); return new(0, "", ""); }
        public Task<LocalContainerApplicationCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken,
            bool throwOnError = true, TimeSpan? timeout = null, string? workingDirectory = null) => Task.FromResult(Run(fileName, arguments));
    }
}
