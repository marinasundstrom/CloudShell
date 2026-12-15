using CloudShell.ControlPlane.Providers;
using CloudShell.ResourceModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Tests;

public sealed class HostInfrastructureRuntimeTests
{
    [Fact]
    public async Task Provision_RetainsDataAndUsesStableContainedPathAcrossRestarts()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var resource = Volume("storage.volume:../../outside");
            var provisioner = new DirectoryLocalVolumeProvisioner(root);
            var path = provisioner.GetVolumeDirectory(resource);
            Assert.Equal(root, Path.GetDirectoryName(path));
            Assert.Equal(64, Path.GetFileName(path).Length);
            Assert.Equal(path, provisioner.GetVolumeDirectory(Volume(resource.EffectiveResourceId.ToUpperInvariant())));
            Assert.Equal("storage.volume.provisioned", Assert.Single(await provisioner.ProvisionAsync(resource)).Code);
            await File.WriteAllTextAsync(Path.Combine(path, "data.txt"), "retained");
            var restarted = new DirectoryLocalVolumeProvisioner(root);
            Assert.Equal(path, restarted.GetVolumeDirectory(resource));
            Assert.Equal("storage.volume.provisioned", Assert.Single(await restarted.ProvisionAsync(resource)).Code);
            Assert.Equal("retained", await File.ReadAllTextAsync(Path.Combine(path, "data.txt")));
            Assert.NotEqual(path, provisioner.GetVolumeDirectory(Volume("storage.volume:other")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Provision_RejectsRedirectedDirectoryAndDoesNotTouchTarget()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var target = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var resource = Volume("storage.volume:linked");
            var provisioner = new DirectoryLocalVolumeProvisioner(root);
            var path = provisioner.GetVolumeDirectory(resource);
            Directory.CreateSymbolicLink(path, target);
            Assert.Equal("storage.volume.pathRedirected", Assert.Single(await provisioner.ProvisionAsync(resource)).Code);
            Assert.False(Directory.Exists(target));
            if (OperatingSystem.IsWindows()) Directory.Delete(path);
            else File.Delete(path);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Provision_ReturnsSafeFailureAndHonorsCancellation()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        await File.WriteAllTextAsync(root, "file blocking storage root");
        try
        {
            var provisioner = new DirectoryLocalVolumeProvisioner(root);
            var resource = Volume("storage.volume:test");
            var failure = Assert.Single(await provisioner.ProvisionAsync(resource));
            Assert.Equal(ResourceDefinitionDiagnosticSeverity.Error, failure.Severity);
            Assert.DoesNotContain(root, failure.Message);
            Assert.Throws<OperationCanceledException>(() => provisioner.ProvisionAsync(resource, new CancellationToken(true)));
            Assert.Throws<ArgumentException>(() => new DirectoryLocalVolumeProvisioner("relative"));
        }
        finally { File.Delete(root); }
    }

    [Fact]
    public async Task Inspect_CountsCurrentValuesWithoutDisclosingKeysOrValues()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["private:key"] = "secret-value",
            ["other"] = "value",
            ["empty"] = ""
        }).Build();
        var inspector = new RegisteredHostConfigurationSourceInspector(
            [new("host", configuration)]);
        var resource = Configuration("HOST");
        var result = Assert.Single(await inspector.InspectAsync(resource));
        Assert.Contains("3 configured entries", result.Message);
        Assert.DoesNotContain("private", result.Message);
        Assert.DoesNotContain("secret-value", result.Message);
        Assert.Equal("3", inspector.GetAttributes(resource)!["configuration.entries.count"]);
        configuration["additional"] = "new";
        Assert.Contains("4 configured entries", Assert.Single(await inspector.InspectAsync(resource)).Message);
        Assert.Equal("configuration.host.sourceNotRegistered", Assert.Single(
            await inspector.InspectAsync(Configuration("not-approved"))).Code);
        Assert.Throws<OperationCanceledException>(() => inspector.InspectAsync(resource, new CancellationToken(true)));
    }

    [Fact]
    public async Task Inspect_DoesNotDiscloseProviderExceptions()
    {
        var inspector = new RegisteredHostConfigurationSourceInspector([new("host", new ThrowingConfiguration())]);
        var diagnostic = Assert.Single(await inspector.InspectAsync(Configuration("host")));
        Assert.Equal("configuration.host.inspectionFailed", diagnostic.Code);
        Assert.Equal(ResourceDefinitionDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.DoesNotContain("secret", diagnostic.Message);
    }

    [Fact]
    public async Task HostRegistration_ReplacesFallbacksAndExecutesThroughProviderDispatcher()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var services = new ServiceCollection();
            services.AddBuiltInResourceModelProviderTypes();
            services.AddDirectoryLocalVolumeProvisioner(root);
            services.AddHostConfigurationInspectionSource("host", new ConfigurationBuilder().Build());
            services.AddBuiltInResourceModelProviderTypes();
            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var dispatcher = scope.ServiceProvider.GetRequiredService<IProviderExecutionDispatcher>();
            foreach (var (resource, operation, instruction, capability) in new[]
            {
                (Volume("storage.volume:test"), "storage.volume.provision", ProviderExecutionInstructionTypes.FileSystemProvision, ProviderExecutionCapabilities.FileSystem),
                (Configuration("host"), "configuration.host.inspect", ProviderExecutionInstructionTypes.HostConfigurationSourceInspect, ProviderExecutionCapabilities.RuntimeObservation)
            })
            {
                var result = await dispatcher.ExecuteAsync(ProviderExecutionRequests.CreateForResource(
                    resource, operation, instruction, [capability], [resource]));
                Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error);
                Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code is "storage.volume.provisioned" or "configuration.host.inspected");
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static Resource Volume(string id)
    {
        var provider = new LocalVolumeResourceTypeProvider();
        return new ResourceResolver([LocalVolumeResourceTypeProvider.ClassDefinition], [provider.TypeDefinition])
            .Resolve(new ResourceState("volume", provider.TypeId, ResourceId: id));
    }

    private static Resource Configuration(string source)
    {
        var provider = new HostConfigurationSourceResourceTypeProvider();
        return new ResourceResolver([HostConfigurationSourceResourceTypeProvider.ClassDefinition], [provider.TypeDefinition])
            .Resolve(new ResourceState("configuration", provider.TypeId, ResourceId: "configuration.host:test",
                Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                { [HostConfigurationSourceResourceTypeProvider.Attributes.Source] = source }));
    }

    private sealed class ThrowingConfiguration : IConfiguration
    {
        public string? this[string key] { get => throw new IOException("secret"); set => throw new IOException("secret"); }
        public IEnumerable<IConfigurationSection> GetChildren() => throw new IOException("secret");
        public Microsoft.Extensions.Primitives.IChangeToken GetReloadToken() => throw new NotSupportedException();
        public IConfigurationSection GetSection(string key) => throw new IOException("secret");
    }
}
