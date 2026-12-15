using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ResourceModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.Tests;

public sealed class LocalProcessVolumeAttachmentTests
{
    [Fact]
    public async Task LiveProcess_WritesThroughMountAndRestartRetainsData()
    {
        if (OperatingSystem.IsWindows()) return; // Real process probe uses POSIX sh; path validation tests remain portable.
        using var fixture = new Fixture();
        var resource = fixture.Resource;
        using (var runtime = new ExecutableApplicationProcessRuntimeController(fixture.Attachments))
        {
            Assert.Empty(await runtime.StartAsync(resource));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!File.Exists(Path.Combine(fixture.VolumePath, "probe")) ||
                await File.ReadAllTextAsync(Path.Combine(fixture.VolumePath, "probe"), timeout.Token) != "persisted")
                await Task.Delay(20, timeout.Token);
            Assert.Equal("persisted", await File.ReadAllTextAsync(Path.Combine(fixture.VolumePath, "probe")));
        }
        Assert.Null(new DirectoryInfo(Path.Combine(fixture.Root, "data")).LinkTarget);
        using (var lease = await fixture.Attachments.AttachAsync(resource, fixture.Root))
            Assert.Equal("persisted", await File.ReadAllTextAsync(Path.Combine(fixture.Root, "data", "probe")));
        Assert.True(File.Exists(Path.Combine(fixture.VolumePath, "probe")));
    }

    [Theory]
    [InlineData("../outside", false)]
    [InlineData("/absolute", false)]
    [InlineData("data", true)]
    [InlineData("missing/data", false)]
    [InlineData(".", false)]
    public async Task InvalidMount_IsRejectedBeforeCreatingLinks(string target, bool readOnly)
    {
        using var fixture = new Fixture(target, readOnly);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await fixture.Attachments.AttachAsync(fixture.Resource, fixture.Root));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "data")));
    }

    [Fact]
    public async Task ExistingTarget_IsNeverReplaced()
    {
        using var fixture = new Fixture();
        await File.WriteAllTextAsync(Path.Combine(fixture.Root, "data"), "keep");
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await fixture.Attachments.AttachAsync(fixture.Resource, fixture.Root));
        Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(fixture.Root, "data")));
    }

    [Fact]
    public async Task FailedLaunch_RemovesLinkButRetainsVolume()
    {
        using var fixture = new Fixture(executable: "/missing-cloudshell-test-executable");
        using var runtime = new ExecutableApplicationProcessRuntimeController(fixture.Attachments);
        Assert.Contains(await runtime.StartAsync(fixture.Resource), d => d.Code == "application.executable.processStartFailed");
        Assert.Null(new DirectoryInfo(Path.Combine(fixture.Root, "data")).LinkTarget);
        Assert.True(Directory.Exists(fixture.VolumePath));
    }

    [Fact]
    public async Task MissingAdapter_RejectsMountedProcessBeforeLaunch()
    {
        using var fixture = new Fixture();
        using var runtime = new ExecutableApplicationProcessRuntimeController();
        Assert.Contains(await runtime.StartAsync(fixture.Resource), d => d.Code == "application.executable.volumeAttachmentFailed");
    }

    [Fact]
    public async Task Cleanup_DoesNotRemoveReplacementOrBackingData()
    {
        using var fixture = new Fixture();
        var lease = await fixture.Attachments.AttachAsync(fixture.Resource, fixture.Root);
        var target = Path.Combine(fixture.Root, "data");
        Directory.Delete(target);
        Directory.CreateDirectory(target);
        await File.WriteAllTextAsync(Path.Combine(target, "keep"), "replacement");
        lease.Dispose();
        Assert.True(File.Exists(Path.Combine(target, "keep")));
        Assert.True(Directory.Exists(fixture.VolumePath));
    }

    [Fact]
    public async Task SymlinkParent_IsRejectedAndCancellationCreatesNoLink()
    {
        using var fixture = new Fixture("alias/data");
        Directory.CreateDirectory(Path.Combine(fixture.Root, "real"));
        Directory.CreateSymbolicLink(Path.Combine(fixture.Root, "alias"), Path.Combine(fixture.Root, "real"));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await fixture.Attachments.AttachAsync(fixture.Resource, fixture.Root));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "real", "data")));
        using var valid = new Fixture();
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await valid.Attachments.AttachAsync(valid.Resource, valid.Root, new CancellationToken(true)));
        Assert.Null(new DirectoryInfo(Path.Combine(valid.Root, "data")).LinkTarget);
    }

    [Fact]
    public async Task CancelDuringAttachment_LeavesStoppedStateWithoutLaunching()
    {
        using var fixture = new Fixture();
        var attachments = new BlockingAttachments();
        await using var runtime = new ExecutableApplicationProcessRuntimeController(attachments);
        using var cancellation = new CancellationTokenSource();
        var start = runtime.StartAsync(fixture.Resource, cancellation.Token).AsTask();
        await attachments.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ExecutableProcessStatus.Starting, runtime.GetSnapshot(fixture.Resource.EffectiveResourceId).Status);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
        Assert.Equal(ExecutableProcessStatus.Stopped, runtime.GetSnapshot(fixture.Resource.EffectiveResourceId).Status);
        Assert.Null(runtime.GetSnapshot(fixture.Resource.EffectiveResourceId).ProcessId);
    }

    private sealed class BlockingAttachments : ILocalProcessVolumeAttachments
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async ValueTask<IDisposable> AttachAsync(Resource resource, string workingDirectory, CancellationToken cancellationToken = default)
        {
            Entered.SetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Unreachable");
        }
    }

    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(OperatingSystem.IsMacOS() ? "/private/tmp" : Path.GetTempPath(), "cloudshell-process-" + Guid.NewGuid().ToString("N"));
        public Resource Resource { get; }
        public string VolumePath { get; }
        public ILocalProcessVolumeAttachments Attachments => Services.GetRequiredService<ILocalProcessVolumeAttachments>();
        private ServiceProvider Services { get; }
        public Fixture(string target = "data", bool readOnly = false, string executable = "/bin/sh")
        {
            Directory.CreateDirectory(Root);
            var graph = new ResourceGraphBuilder();
            var volume = graph.AddLocalVolume("files");
            var app = graph.AddExecutableApplication("worker").WithCommand(executable, "-c \"printf persisted > data/probe\"", Root).MountVolume(volume, target, readOnly);
            var services = new ServiceCollection();
            services.AddSingleton<IHostEnvironment>(new HostEnvironment(Root));
            services.AddExecutableApplicationResourceType();
            services.AddLocalVolumeResourceType();
            services.AddDirectoryLocalVolumeProvisioner(Path.Combine(Root, "volumes"));
            services.AddLocalProcessVolumeAttachments();
            var resourceResolver = new ResourceResolver(
                [ExecutableApplicationResourceTypeProvider.ClassDefinition, LocalVolumeResourceTypeProvider.ClassDefinition],
                [new ExecutableApplicationResourceTypeProvider().TypeDefinition, new LocalVolumeResourceTypeProvider().TypeDefinition],
                capabilityAttributeProviders: [new VolumeConsumerCapabilityProvider()]);
            var states = graph.BuildGraph().Resources.Select(d => resourceResolver.Resolve(d).State).ToArray();
            services.AddInMemoryResourceModelGraph(states);
            services.AddResourceModelGraphServices();
            Services = services.BuildServiceProvider();
            var resolver = Services.GetRequiredService<ResourceGraphResolver>();
            var resolved = resolver.ResolveResourceAndDependencies(new ResourceGraphSnapshot(ResourceGraphVersion.Initial, states), app.EffectiveResourceId);
            Resource = resolved.Resources.Single(r => r.EffectiveResourceId == app.EffectiveResourceId);
            VolumePath = Services.GetRequiredService<DirectoryLocalVolumeProvisioner>().GetVolumeDirectory(resolved.Resources.Single(r => r.EffectiveResourceId == volume.EffectiveResourceId));
        }
        public void Dispose() { Services.Dispose(); if (Directory.Exists(Root)) Directory.Delete(Root, true); }
    }

    private sealed class HostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
