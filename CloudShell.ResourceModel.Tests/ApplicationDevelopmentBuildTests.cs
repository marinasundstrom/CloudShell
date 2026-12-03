using CloudShell.ControlPlane.Providers;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ResourceModel.Tests;
public sealed class ApplicationDevelopmentBuildTests
{
    [Fact]
    public void JavaScriptBuildIsExplicitAndIndependentOfRunScript()
    {
        var provider = new JavaScriptAppResourceTypeProvider();
        var builder = new JavaScriptAppResourceDefinitionBuilder("web").WithProjectPath(".").WithScript("dev");
        var resolver = new ResourceResolver([JavaScriptAppResourceTypeProvider.ClassDefinition], [provider.TypeDefinition]);
        Assert.False(ApplicationDevelopmentBuild.CanBuild(resolver.Resolve(builder.Build())));
        builder.WithBuildScript("build");
        var command = ApplicationDevelopmentBuild.CreateCommand(resolver.Resolve(builder.Build()));
        Assert.Equal(["run", "build"], command.ArgumentList);
    }

    [Fact]
    public void BuildActionsUseLifecyclePermissionAndRestartConfirmation()
    {
        Assert.Equal(CommonResourceOperationPermissions.LifecycleAction, ResourceActionPermissions.GetRequiredPermission(ResourceAction.Rebuild));
        Assert.Equal(CommonResourceOperationPermissions.LifecycleAction, ResourceActionPermissions.GetRequiredPermission(ResourceAction.RebuildAndRestart));
        Assert.Equal(ResourceActionKind.Restart, ResourceAction.RebuildAndRestart.Kind);
        Assert.True(ResourceAction.RebuildAndRestart.RequiresConfirmation);
        Assert.False(ResourceAction.Rebuild.RequiresConfirmation);
    }

    [Theory]
    [InlineData("rebuild", false)]
    [InlineData("rebuild-and-restart", true)]
    public async Task ProviderDispatchUsesConfiguredDevelopmentRuntime(string operation, bool restart)
    {
        var runtime = new RecordingRuntime();
        var services = new ServiceCollection();
        services.AddSingleton<IAspNetCoreProjectRuntimeController>(runtime);
        services.AddDotnetAppResourceType();
        await using var container = services.BuildServiceProvider();
        var resolver = new ResourceResolver([AspNetCoreProjectResourceTypeProvider.ClassDefinition], [new AspNetCoreProjectResourceTypeProvider().TypeDefinition]);
        var resource = resolver.Resolve(new AspNetCoreProjectResourceDefinitionBuilder("web").WithProjectPath("web.csproj").Build());
        var dispatcher = container.GetRequiredService<IProviderExecutionDispatcher>();
        await dispatcher.ExecuteAsync(ProviderExecutionRequests.CreateForResource(resource, operation,
            "application." + operation, [ProviderExecutionCapabilities.Processes], [resource]));
        Assert.Equal(1, runtime.Calls);
        Assert.Equal(restart, runtime.Restart);
    }

    private sealed class RecordingRuntime : IAspNetCoreProjectRuntimeController, IApplicationDevelopmentRuntime
    {
        public int Calls;
        public bool Restart;
        public bool CanBuild(CloudShell.ResourceModel.Resource resource) => true;
        public AspNetCoreProjectRuntimeStatus GetStatus(CloudShell.ResourceModel.Resource resource) => AspNetCoreProjectRuntimeStatus.Stopped;
        public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(CloudShell.ResourceModel.Resource resource, ResourceOperationId operationId, CancellationToken cancellationToken = default) => throw new InvalidOperationException();
        public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> RebuildAsync(CloudShell.ResourceModel.Resource resource, bool restart, CancellationToken cancellationToken)
        {
            Calls++;
            Restart = restart;
            return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>([]);
        }
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RebuildDoesNotStartAndFailedRebuildAndRestartDoesNotLaunch()
    {
        if (OperatingSystem.IsWindows()) return;
        var directory = Path.Combine(Path.GetTempPath(), "cloudshell-build-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var tool = Path.Combine(directory, "fake-go");
            await File.WriteAllTextAsync(tool, "#!/bin/sh\nif [ \"$1\" = build ]; then\n echo building\n if [ -f fail ]; then exit 1; fi\n exit 0\nfi\necho started >> starts\nexec sleep 60\n");
            File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var builder = new GoAppResourceDefinitionBuilder("app").WithProjectPath(directory);
            builder.SetAttribute(GoAppResourceTypeProvider.Attributes.Command, tool);
            var resolver = new ResourceResolver([GoAppResourceTypeProvider.ClassDefinition], [new GoAppResourceTypeProvider().TypeDefinition]);
            var resource = resolver.Resolve(builder.Build());
            await using var runtime = new GoAppProcessRuntimeController(supervisionOptions: Options.Create(new ProcessRuntimeSupervisionOptions { ShutdownGracePeriod = TimeSpan.Zero }));
            Assert.Empty(await runtime.RebuildAsync(resource, false, default));
            Assert.False(File.Exists(Path.Combine(directory, "starts")));
            Assert.Empty(await runtime.RebuildAsync(resource, true, default));
            Assert.Equal(GoAppRuntimeStatus.Running, runtime.GetStatus(resource));
            for (var attempt = 0; attempt < 100 && !File.Exists(Path.Combine(directory, "starts")); attempt++) await Task.Delay(20);
            Assert.True(File.Exists(Path.Combine(directory, "starts")));
            Assert.Empty(await runtime.RebuildAsync(resource, false, default));
            Assert.Equal(GoAppRuntimeStatus.Running, runtime.GetStatus(resource));
            await File.WriteAllTextAsync(Path.Combine(directory, "fail"), "fail");
            Assert.NotEmpty(await runtime.RebuildAsync(resource, true, default));
            Assert.NotEqual(GoAppRuntimeStatus.Running, runtime.GetStatus(resource));
            Assert.Single(await File.ReadAllLinesAsync(Path.Combine(directory, "starts")));
        }
        finally { Directory.Delete(directory, true); }
    }
}
