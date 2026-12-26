using Microsoft.Extensions.Configuration;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.Notifications;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Usage;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.DeploymentArtifacts;
using CloudShell.ControlPlane.Logs;
using CloudShell.ControlPlane.Notifications;
using CloudShell.ControlPlane.Observability;
using CloudShell.ControlPlane.ResourceManager;
using CloudShell.ControlPlane.ResourceManager.Deployment;
using CloudShell.ControlPlane.ResourceManager.Health;
using CloudShell.ControlPlane.ResourceManager.Identity;
using CloudShell.ControlPlane.ResourceManager.Orchestration;
using CloudShell.ControlPlane.ResourceManager.Platform;
using CloudShell.ControlPlane.ResourceManager.Recovery;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ControlPlane.Usage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using GraphResource = CloudShell.ResourceModel.Resource;
using GraphResourceAttributeId = CloudShell.ResourceModel.ResourceAttributeId;
using GraphResourceAttributeValue = CloudShell.ResourceModel.ResourceAttributeValue;
using GraphResourceDefinition = CloudShell.ResourceModel.ResourceDefinition;
using GraphResourceDefinitionDiagnostic = CloudShell.ResourceModel.ResourceDefinitionDiagnostic;
using GraphResourceDefinitionDiagnosticCodes = CloudShell.ResourceModel.ResourceDefinitionDiagnosticCodes;
using GraphResourceDefinitionApplyProvider = CloudShell.ResourceModel.IResourceDefinitionApplyProvider;
using GraphResourceAttributeValueMap = CloudShell.ResourceModel.ResourceAttributeValueMap;
using GraphResourceChangeApplyProvider = CloudShell.ResourceModel.IResourceChangeApplyProvider;
using GraphResourceOperationId = CloudShell.ResourceModel.ResourceOperationId;
using GraphResourceState = CloudShell.ResourceModel.ResourceState;
using GraphResourceTemplate = CloudShell.ResourceModel.ResourceTemplate;
using GraphResourceTypeProvider = CloudShell.ResourceModel.IResourceTypeProvider;

namespace CloudShell.ControlPlane.Tests;

public sealed class InProcessControlPlaneResourceStateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResourceActionOwnsScopeUntilCompletionAfterCallerScopeIsDisposed(bool cancel)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var leases = new List<ActionScopeLease>();
        var services = new ServiceCollection();
        services.AddScoped(_ => { var lease = new ActionScopeLease(); leases.Add(lease); return lease; });
        services.AddScoped(sp => CreateControlPlaneHost(
            [CreateResource("target", ResourceState.Stopped)],
            new ScopedActionProvider(sp, entered, release),
            operationScopes: sp.GetRequiredService<IServiceScopeFactory>()).ControlPlane);
        await using var root = services.BuildServiceProvider();
        var caller = root.CreateAsyncScope();
        var controlPlane = caller.ServiceProvider.GetRequiredService<InProcessControlPlane>();
        var changes = new List<ResourceChangeNotification>();
        controlPlane.ResourcesChanged += (_, change) => changes.Add(change);
        using var cancellation = new CancellationTokenSource();
        var operation = controlPlane.ExecuteResourceActionAsync(new("target", "start"), cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await caller.DisposeAsync();
        Assert.False(Assert.Single(leases).Disposed);
        if (cancel)
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        else
        {
            release.SetResult();
            await operation;
            Assert.Contains(changes, change => change.Kind == ResourceChangeKind.ResourceActionExecuted);
        }
        Assert.True(leases[0].Disposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResourceActionOwnedScopeStillEnforcesAuthorization(bool denyCaller)
    {
        var provider = new TestResourceProvider();
        IServiceProvider? callerServices = null;
        var services = new ServiceCollection();
        services.AddScoped(sp => CreateControlPlaneHost(
            [CreateResource("target", ResourceState.Stopped)], provider,
            authorization: (sp == callerServices) == denyCaller
                ? new DenyAuthorizationService()
                : new AllowAllAuthorizationService(),
            operationScopes: sp.GetRequiredService<IServiceScopeFactory>()).ControlPlane);
        await using var root = services.BuildServiceProvider();
        await using var caller = root.CreateAsyncScope();
        callerServices = caller.ServiceProvider;
        await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() => callerServices
            .GetRequiredService<InProcessControlPlane>().ExecuteResourceActionAsync(new("target", "start")));
        Assert.Empty(provider.ExecutedActions);
    }

    private sealed class ActionScopeLease : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class ScopedActionProvider(IServiceProvider services, TaskCompletionSource entered,
        TaskCompletionSource release) : IResourceProvider, IResourceProcedureProvider
    {
        public string Id => "test";
        public string DisplayName => "Test";
        public IReadOnlyList<Resource> GetResources() => [];
        public Task<ResourceProcedureResult> DeleteAsync(ResourceProcedureContext context,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public async Task<ResourceProcedureResult> ExecuteActionAsync(ResourceProcedureContext context,
            ResourceAction action, CancellationToken cancellationToken = default)
        {
            var lease = services.GetRequiredService<ActionScopeLease>();
            entered.SetResult();
            await release.Task.WaitAsync(cancellationToken);
            Assert.Same(lease, services.GetRequiredService<ActionScopeLease>());
            Assert.False(lease.Disposed);
            return ResourceProcedureResult.Completed("Started.");
        }
    }

    public static TheoryData<ResourceState, string[]> StateResourceActionCapabilities =>
        new()
        {
            { ResourceState.Running, [ResourceActionIds.Stop, ResourceActionIds.Pause, ResourceActionIds.Restart] },
            { ResourceState.Starting, [ResourceActionIds.Stop, ResourceActionIds.Restart] },
            { ResourceState.Stopping, [ResourceActionIds.Stop] },
            { ResourceState.Paused, [ResourceActionIds.Start, ResourceActionIds.Stop] },
            { ResourceState.Degraded, [ResourceActionIds.Stop, ResourceActionIds.Pause, ResourceActionIds.Restart] },
            { ResourceState.Stopped, [ResourceActionIds.Start] },
            { ResourceState.Unknown, [ResourceActionIds.Start] }
        };

    [Theory]
    [MemberData(nameof(StateResourceActionCapabilities))]
    public async Task GetResourceOperationCapabilities_ReturnsStateSpecificResourceActionCapabilities(
        ResourceState state,
        string[] expectedExecutableActionIds)
    {
        var resource = CreateResource("target", state);
        var controlPlane = CreateControlPlane([resource]);

        var capabilities = await controlPlane.GetResourceOperationCapabilitiesAsync([resource.Id]);

        var capability = Assert.Single(capabilities).Value;
        Assert.True(capability.CanManage);
        Assert.True(capability.CanDelete);
        Assert.Equal(
            expectedExecutableActionIds.Order(StringComparer.OrdinalIgnoreCase),
            capability.ExecutableActionIds.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(
            resource.ResourceActions.Select(action => action.Id).Order(StringComparer.OrdinalIgnoreCase),
            capability.ResourceActionCapabilities.Select(action => action.ActionId).Order(StringComparer.OrdinalIgnoreCase));
        Assert.All(
            capability.ResourceActionCapabilities.Where(action => !action.CanExecute),
            action => Assert.False(string.IsNullOrWhiteSpace(action.Reason)));
    }

    private sealed class AccessDirectory : IResourceAccessPrincipalResolver
    {
        public int Calls;
        public Action? OnLookup;
        public Task<ClaimsPrincipal?> ResolveAsync(string identifier, CancellationToken cancellationToken)
        {
            Calls++;
            OnLookup?.Invoke();
            if (identifier == "error") throw new InvalidOperationException("private directory detail");
            if (identifier != "reader") return Task.FromResult<ClaimsPrincipal?>(null);
            return Task.FromResult<ClaimsPrincipal?>(new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, "private-id"),
                new Claim(ClaimTypes.Role, "CloudShell.Reader"),
                new Claim(CloudShellAuthorizationClaimTypes.ResourceGroup, "orders")
            ], "directory")));
        }
    }

    [Fact]
    public async Task InspectResourceAccessRequiresExplicitScopeBeforeLookupAndLimitsGroupDetails()
    {
        var directory = new AccessDirectory();
        var orders = CreateResource("app", ResourceState.Stopped);
        var other = CreateResource("another", ResourceState.Stopped);
        IControlPlane Plane(params Claim[] claims) => CreateControlPlaneHost([orders, other],
            groups: [new("orders", "Orders", "", ["app"]), new("other", "Other", "", ["another"])],
            authorization: CreateClaimsAuthorization(claims), accessDirectory: directory).ControlPlane;
        var reader = new Claim(ClaimTypes.Role, "CloudShell.Reader");
        var scope = new Claim(CloudShellAuthorizationClaimTypes.ResourceGroup, "orders");
        var inspect = new Claim(CloudShellAuthorizationClaimTypes.Permission, CloudShellPermissions.Resources.InspectAccess);
        var manager = Plane(reader, scope, new Claim(CloudShellAuthorizationClaimTypes.Permission, CloudShellPermissions.Resources.Manage));
        Assert.False((await manager.GetEffectiveAccessAsync("app"))!.CanInspectPrincipals);
        Assert.Null(await manager.InspectResourceAccessAsync("app", "reader"));
        Assert.Null(await Plane(scope, inspect).InspectResourceAccessAsync("app", "reader"));
        var admin = Plane(reader, scope, inspect);
        Assert.Null(await admin.InspectResourceAccessAsync("another", "reader"));
        Assert.Null(await admin.InspectResourceAccessAsync("app", "invalid\n"));
        Assert.Equal(0, directory.Calls);
        Assert.True((await admin.GetEffectiveAccessAsync("app"))!.CanInspectPrincipals);
        var report = await admin.InspectResourceAccessAsync("app", "reader");
        Assert.NotNull(report);
        Assert.True(report.IsDirectorySnapshot);
        Assert.False(report.CanInspectPrincipals);
        Assert.Equal(ResourceAccessLevel.Read, report.AccessLevel);
        Assert.Equal("orders", report.ResourceGroupId);
        Assert.DoesNotContain("private-id", JsonSerializer.Serialize(report));
        Assert.Null(await admin.InspectResourceAccessAsync("app", "unknown"));
        Assert.Null(await admin.InspectResourceAccessAsync("app", "error"));
        Assert.Null(await Plane(reader, inspect, new Claim(CloudShellAuthorizationClaimTypes.ResourceGroup, "other"))
            .InspectResourceAccessAsync("another", "reader"));

        var direct = Plane(reader, scope, new Claim(CloudShellAuthorizationClaimTypes.ResourcePermission,
            ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue("app", CloudShellPermissions.Resources.InspectAccess)));
        var limited = await direct.InspectResourceAccessAsync("app", "reader");
        Assert.NotNull(limited);
        Assert.Null(limited.ResourceGroupId);
        Assert.Empty(limited.GroupPermissions);
    }

    [Fact]
    public async Task InspectResourceAccessRechecksAuthorityAfterDirectoryLookup()
    {
        var options = new CloudShellAuthenticationOptions();
        options.RolePermissions["Inspector"] = [CloudShellPermissions.Resources.InspectAccess, CloudShellPermissions.Resources.Read];
        options.RoleResourceGroups["Inspector"] = ["orders"];
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Inspector")], "test"))
        };
        var auth = new ClaimsCloudShellAuthorizationService(new HttpContextAccessor { HttpContext = context }, Options.Create(options));
        var directory = new AccessDirectory { OnLookup = () => options.RolePermissions.Remove("Inspector") };
        var plane = CreateControlPlaneHost([CreateResource("app", ResourceState.Stopped)],
            groups: [new("orders", "Orders", "", ["app"])], authorization: auth, accessDirectory: directory).ControlPlane;
        Assert.Null(await plane.InspectResourceAccessAsync("app", "reader"));
        Assert.Equal(1, directory.Calls);
    }

    [Fact]
    public async Task EffectiveAccessExplainsOnlyCompleteGrantsAndDeduplicatesActionPermissions()
    {
        var reader = CreateClaimsAuthorization(
            new Claim(ClaimTypes.Role, "CloudShell.Reader"),
            new Claim(ClaimTypes.Role, "unmapped-private-role"),
            new Claim(CloudShellAuthorizationClaimTypes.ResourceGroup, "*"),
            new Claim(CloudShellAuthorizationClaimTypes.ResourcePermission,
                ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue("app", CommonResourceOperationPermissions.LifecycleAction)));
        var plane = CreateControlPlane([CreateResource("app", ResourceState.Stopped)], authorization: reader);
        var report = await plane.GetEffectiveAccessAsync("app");
        Assert.NotNull(report);
        Assert.Equal(ResourceAccessLevel.Operate, report.AccessLevel);
        Assert.Equal(3, report.ResourcePermissions.Count);
        var read = report.ResourcePermissions.Single(p => p.Permission == CloudShellPermissions.Resources.Read);
        Assert.True(read.Allowed);
        Assert.Contains(new ResourceGrantSource(ResourceGrantSourceKind.RolePermission, "CloudShell.Reader"), read.Sources);
        Assert.Contains(new ResourceGrantSource(ResourceGrantSourceKind.ResourceGroupClaim, Wildcard: true), read.Sources);
        var lifecycle = report.ResourcePermissions.Single(p => p.Permission == CommonResourceOperationPermissions.LifecycleAction);
        Assert.Equal(ResourceGrantSourceKind.ResourcePermissionClaim, Assert.Single(lifecycle.Sources).Kind);
        Assert.Empty(Assert.Single(report.ResourcePermissions, p => !p.Allowed).Sources);
        Assert.DoesNotContain("unmapped-private-role", JsonSerializer.Serialize(report));
        Assert.Null(await plane.GetEffectiveAccessAsync("missing"));
    }

    [Fact]
    public async Task EffectiveAccessWithholdsHiddenTargetsAndExplainsManageFallback()
    {
        var app = CreateResource("app", ResourceState.Stopped);
        var denied = CreateControlPlane([app], authorization: CreateClaimsAuthorization(
            new Claim(ClaimTypes.Role, "CloudShell.Reader"),
            new Claim(CloudShellAuthorizationClaimTypes.ResourceGroup, "another-group")));
        Assert.Null(await denied.GetEffectiveAccessAsync("app"));

        var manage = CreateClaimsAuthorization(new Claim(CloudShellAuthorizationClaimTypes.ResourcePermission,
            ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue("app", CloudShellPermissions.Resources.Manage)));
        var report = await CreateControlPlane([app], authorization: manage).GetEffectiveAccessAsync("app");
        Assert.NotNull(report);
        Assert.Null(report.ResourceGroupId);
        Assert.Empty(report.GroupPermissions);
        Assert.Equal(ResourceAccessLevel.Manage, report.AccessLevel);
        Assert.All(report.ResourcePermissions, p => Assert.True(p.Allowed));
        Assert.All(report.ResourcePermissions.Where(p => p.Permission != CloudShellPermissions.Resources.Manage),
            p => Assert.Equal(ResourceGrantSourceKind.ManagePermission, Assert.Single(p.Sources).Kind));
    }

    [Fact]
    public async Task GetResourceOperationCapabilities_UsesActionSpecificPermissions()
    {
        var resource = CreateResource(
            "target",
            ResourceState.Running,
            actions:
            [
                ResourceAction.Start,
                ResourceAction.Stop,
                ResourceAction.Pause,
                ResourceAction.Restart,
                new ResourceAction("custom", "Custom")
            ]);
        var controlPlane = CreateControlPlane(
            [resource],
            authorization: new PermissionAuthorizationService(
                CloudShellPermissions.Resources.Actions.Lifecycle));

        var capabilities = await controlPlane.GetResourceOperationCapabilitiesAsync([resource.Id]);

        var capability = Assert.Single(capabilities).Value;
        Assert.False(capability.CanManage);
        Assert.False(capability.CanDelete);
        Assert.Equal(
            [
                ResourceActionIds.Pause,
                ResourceActionIds.Restart,
                ResourceActionIds.Stop
            ],
            capability.ExecutableActionIds.Order(StringComparer.OrdinalIgnoreCase));
        Assert.True(capability.CanExecuteAction(ResourceActionIds.Stop));
        Assert.True(capability.CanExecuteAction(ResourceActionIds.Pause));
        Assert.False(capability.CanExecuteAction("custom"));
        Assert.Equal(
            "The 'CloudShell.Resources/resources/actions/execute/action' or 'resources.manage' permission is required for resource 'target'.",
            capability.GetActionUnavailableReason("custom"));
    }

    [Fact]
    public async Task GetResourceOperationCapabilities_UsesUserResourcePermissionClaims()
    {
        var resource = CreateResource("target", ResourceState.Running);
        var controlPlane = CreateControlPlane(
            [resource],
            authorization: CreateClaimsAuthorization(
                CreateResourcePermissionClaim(
                    resource.Id,
                    CloudShellPermissions.Resources.Actions.Lifecycle)));

        var capabilities = await controlPlane.GetResourceOperationCapabilitiesAsync([resource.Id]);

        var capability = Assert.Single(capabilities).Value;
        Assert.False(capability.CanManage);
        Assert.False(capability.CanDelete);
        Assert.Equal(
            [
                ResourceActionIds.Pause,
                ResourceActionIds.Restart,
                ResourceActionIds.Stop
            ],
            capability.ExecutableActionIds.Order(StringComparer.OrdinalIgnoreCase));
        Assert.True(capability.CanExecuteAction(ResourceActionIds.Stop));
        Assert.True(capability.CanExecuteAction(ResourceActionIds.Pause));
        Assert.False(capability.CanExecuteAction(ResourceActionIds.Start));
    }

    [Fact]
    public async Task GetResourceOperationCapabilities_ReturnsMissingContainerHostReason()
    {
        var resource = CreateResource("target", ResourceState.Stopped);
        var controlPlane = CreateControlPlane(
            [resource],
            descriptorProviders:
            [
                new StaticWorkloadDescriptorProvider(
                    resource.Id,
                    new ResourceWorkloadConfiguration(
                        ResourceWorkloadKind.ContainerImage,
                        "api",
                        Image: "example/api:latest",
                        ContainerHostId: "docker:missing"))
            ]);

        var capabilities = await controlPlane.GetResourceOperationCapabilitiesAsync([resource.Id]);

        var capability = Assert.Single(capabilities).Value;
        Assert.False(capability.CanExecuteAction(ResourceActionIds.Start));
        Assert.Equal(
            "Container host 'docker:missing' is not registered.",
            capability.GetActionUnavailableReason(ResourceActionIds.Start));
        Assert.DoesNotContain(ResourceActionIds.Start, capability.ExecutableActionIds);
    }

    [Fact]
    public async Task GetResourceOperationCapabilities_ReturnsMissingContainerHostCapabilityReason()
    {
        var resource = CreateResource("target", ResourceState.Stopped);
        var hostResource = CreateResource("docker:local", ResourceState.Running);
        var controlPlane = CreateControlPlane(
            [resource, hostResource],
            descriptorProviders:
            [
                new StaticWorkloadDescriptorProvider(
                    resource.Id,
                    new ResourceWorkloadConfiguration(
                        ResourceWorkloadKind.ContainerBuild,
                        "api",
                        BuildContext: ".",
                        ContainerHostId: hostResource.Id)),
                new StaticContainerHostDescriptorProvider(
                    hostResource.Id,
                    new ContainerHostDescriptor(
                        hostResource.Id,
                        "Local Docker",
                        ContainerHostKind.Docker,
                        "unix:///var/run/docker.sock",
                        Capabilities: [ContainerHostCapabilityIds.ContainerImage]))
            ]);

        var capabilities = await controlPlane.GetResourceOperationCapabilitiesAsync([resource.Id]);

        var capability = Assert.Single(capabilities).Value;
        Assert.False(capability.CanExecuteAction(ResourceActionIds.Start));
        Assert.Equal(
            "Container host 'docker:local' does not advertise required capability 'container.build'.",
            capability.GetActionUnavailableReason(ResourceActionIds.Start));
    }

    [Fact]
    public async Task GetResourceOperationCapabilities_ReturnsProviderUnavailableReason()
    {
        var resource = CreateResource("target", ResourceState.Stopped);
        var provider = new TestResourceProvider();
        var availability = new TestActionAvailabilityProvider(
            resource.Id,
            ResourceActionIds.Start,
            "Reference target missing.");
        var controlPlane = CreateControlPlane(
            [resource],
            provider,
            actionAvailabilityProviders: [availability]);

        var capabilities = await controlPlane.GetResourceOperationCapabilitiesAsync([resource.Id]);

        var capability = Assert.Single(capabilities).Value;
        Assert.False(capability.CanExecuteAction(ResourceActionIds.Start));
        Assert.Equal(availability.Reason, capability.GetActionUnavailableReason(ResourceActionIds.Start));
        Assert.DoesNotContain(ResourceActionIds.Start, capability.ExecutableActionIds);
        Assert.Empty(provider.ExecutedActions);
    }

    [Fact]
    public async Task GetResourceOperationCapabilities_ReturnsUnsupportedProviderActionReason()
    {
        var resource = CreateResource("target", ResourceState.Running);
        var controlPlane = CreateControlPlane(
            [resource],
            new TestReadOnlyResourceProvider());

        var capabilities = await controlPlane.GetResourceOperationCapabilitiesAsync([resource.Id]);

        var capability = Assert.Single(capabilities).Value;
        Assert.False(capability.CanExecuteAction(ResourceActionIds.Stop));
        Assert.Equal(
            "Provider 'Test' does not support action 'Stop' for resource 'target'.",
            capability.GetActionUnavailableReason(ResourceActionIds.Stop));
        Assert.DoesNotContain(ResourceActionIds.Stop, capability.ExecutableActionIds);
    }

    [Theory]
    [InlineData(ResourceState.Running, ResourceActionIds.Start)]
    [InlineData(ResourceState.Stopping, ResourceActionIds.Start)]
    [InlineData(ResourceState.Stopping, ResourceActionIds.Restart)]
    [InlineData(ResourceState.Stopped, ResourceActionIds.Stop)]
    [InlineData(ResourceState.Paused, ResourceActionIds.Restart)]
    [InlineData(ResourceState.Unknown, ResourceActionIds.Pause)]
    public async Task ExecuteResourceActionAsync_RejectsStateInvalidActions(
        ResourceState state,
        string actionId)
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane([CreateResource("target", state)], provider);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("target", actionId)));

        Assert.Equal(ControlPlaneErrorCodes.ResourceActionUnavailable, exception.Error.Code);
        Assert.Contains("cannot", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_RejectsMissingContainerHostBeforeDispatch()
    {
        var provider = new TestResourceProvider();
        var resource = CreateResource("target", ResourceState.Stopped);
        var controlPlane = CreateControlPlane(
            [resource],
            provider,
            descriptorProviders:
            [
                new StaticWorkloadDescriptorProvider(
                    resource.Id,
                    new ResourceWorkloadConfiguration(
                        ResourceWorkloadKind.ContainerImage,
                        "api",
                        Image: "example/api:latest",
                        ContainerHostId: "docker:missing"))
            ]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("target", ResourceActionIds.Start)));

        Assert.Equal(ControlPlaneErrorCodes.ResourceActionUnavailable, exception.Error.Code);
        Assert.Equal("Container host 'docker:missing' is not registered.", exception.Message);
        Assert.Empty(provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_RejectsProviderUnavailableReasonBeforeDispatch()
    {
        var provider = new TestResourceProvider();
        var resource = CreateResource("target", ResourceState.Stopped);
        var availability = new TestActionAvailabilityProvider(
            resource.Id,
            ResourceActionIds.Start,
            "Reference target missing.");
        var controlPlane = CreateControlPlane(
            [resource],
            provider,
            actionAvailabilityProviders: [availability]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("target", ResourceActionIds.Start)));

        Assert.Equal(ControlPlaneErrorCodes.ResourceActionUnavailable, exception.Error.Code);
        Assert.Equal(availability.Reason, exception.Message);
        Assert.Empty(provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_RejectsUnknownResource()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("missing", ResourceActionIds.Stop)));

        Assert.Equal(ControlPlaneErrorCodes.ResourceNotRegistered, exception.Error.Code);
        Assert.Equal("Resource 'missing' is not registered.", exception.Message);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_RejectsUnknownAction()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("target", "missing")));

        Assert.Equal(ControlPlaneErrorCodes.ResourceActionNotFound, exception.Error.Code);
        Assert.Equal("Resource 'target' does not expose action 'missing'.", exception.Message);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_RejectsUnsupportedProviderActions()
    {
        var provider = new TestReadOnlyResourceProvider();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("target", ResourceActionIds.Stop)));

        Assert.Equal(ControlPlaneErrorCodes.ResourceActionUnsupported, exception.Error.Code);
        Assert.Equal("Provider 'Test' does not support action 'Stop' for resource 'target'.", exception.Message);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_RejectsDeniedManagePermission()
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            authorization: new DenyAuthorizationService());

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("target", ResourceActionIds.Stop)));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Equal(
            "The 'CloudShell.Resources/resources/lifecycle/action' or 'resources.manage' permission is required for resource 'target'.",
            exception.Message);
        Assert.Empty(provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_LogsDeniedActionEvent()
    {
        var provider = new TestResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            authorization: new DenyAuthorizationService(),
            resourceEvents: resourceEvents);

        await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Stop,
                TriggeredBy: "operator")));

        Assert.Empty(provider.ExecutedActions);
        var resourceEvent = Assert.Single(resourceEvents.GetEvents(new ResourceEventQuery(
            ResourceId: "target",
            EventType: ResourceEventTypes.Actions.ForFailedAction(ResourceActionIds.Stop))));
        Assert.Equal("operator", resourceEvent.TriggeredBy);
        Assert.Equal(ResourceSignalSeverity.Warning, resourceEvent.Severity);
        Assert.Equal(
            "Stop action was denied. The 'CloudShell.Resources/resources/lifecycle/action' or 'resources.manage' permission is required for resource 'target'.",
            resourceEvent.Message);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_AllowsActionSpecificPermission()
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            authorization: new PermissionAuthorizationService(
                CloudShellPermissions.Resources.Actions.Lifecycle));

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand("target", ResourceActionIds.Stop));

        Assert.Equal(["target:stop"], provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_AllowsUserResourcePermissionClaim()
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            authorization: CreateClaimsAuthorization(
                CreateResourcePermissionClaim(
                    "target",
                    CloudShellPermissions.Resources.Actions.Lifecycle)));

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand("target", ResourceActionIds.Stop));

        Assert.Equal(["target:stop"], provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_KeepsManagePermissionAsActionSuperset()
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            authorization: new PermissionAuthorizationService(
                CloudShellPermissions.Resources.Manage));

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand("target", ResourceActionIds.Stop));

        Assert.Equal(["target:stop"], provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_UsesCustomActionPermissionWhenDeclared()
    {
        const string actionId = "apply";
        const string permission = "CloudShell.Network/loadBalancers/apply/action";
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane(
            [
                CreateResource(
                    "target",
                    ResourceState.Running,
                    actions:
                    [
                        new ResourceAction(
                            actionId,
                            "Apply",
                            RequiredPermission: permission)
                    ])
            ],
            provider,
            authorization: new PermissionAuthorizationService(permission));

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand("target", actionId));

        Assert.Equal(["target:apply"], provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_AllowsActingResourceIdentityWithGrant()
    {
        var provider = new TestResourceProvider();
        var identity = ResourceIdentityReference.ForResource("caller", "caller-service");
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            authorization: new DenyAuthorizationService(),
            permissionGrants:
            [
                new ResourcePermissionGrant(
                    identity.ToPrincipal(),
                    "target",
                    CloudShellPermissions.Resources.Actions.Lifecycle)
            ]);

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Stop,
                ActingIdentity: identity));

        Assert.Equal(["target:stop"], provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_DoesNotFallBackToUserPermissionForActingResourceIdentity()
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider);

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.ExecuteResourceActionAsync(
                new ExecuteResourceActionCommand(
                    "target",
                    ResourceActionIds.Stop,
                    ActingIdentity: ResourceIdentityReference.ForResource("caller", "caller-service"))));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Empty(provider.ExecutedActions);
    }

    [Fact]
    public async Task GrantResourcePermissionAsync_AddsDeclaredGrant()
    {
        var controlPlane = CreateControlPlane(
            [
                CreateIdentityResource("caller", "caller-service"),
                CreateResource("target", ResourceState.Running)
            ]);

        await controlPlane.GrantResourcePermissionAsync(
            new GrantResourcePermissionCommand(
                ResourcePrincipalReference.ForResourceIdentity("caller", "caller-service"),
                "target",
                CloudShellPermissions.Resources.Actions.Lifecycle));

        var grants = await controlPlane.ListResourcePermissionGrantsAsync(
            new ResourcePermissionGrantQuery(TargetResourceId: "target"));
        var grant = Assert.Single(grants);
        Assert.Equal("caller", grant.Principal.SourceResourceId);
        Assert.Equal("caller-service", grant.Principal.SourceIdentityName);
        Assert.Equal(CloudShellPermissions.Resources.Actions.Lifecycle, grant.Permission);

        var evaluation = await controlPlane.EvaluateResourcePermissionGrantAsync(
            ResourceIdentityReference.ForResource("caller", "caller-service"),
            "target",
            CloudShellPermissions.Resources.Actions.Lifecycle);
        Assert.True(evaluation.IsAllowed);
    }

    [Fact]
    public async Task ListResourcePermissionGrantStatusesAsync_UsesProviderStatus()
    {
        var grant = new ResourcePermissionGrant(
            ResourcePrincipalReference.ForResourceIdentity("caller", "caller-service"),
            "target",
            CloudShellPermissions.Resources.Actions.Lifecycle);
        var controlPlane = CreateControlPlane(
            [
                CreateIdentityResource("caller", "caller-service"),
                CreateResource("target", ResourceState.Running)
            ],
            permissionGrants: [grant],
            permissionGrantStatusProviders:
            [
                new TestPermissionGrantStatusProvider(
                    "test.status",
                    ResourcePermissionGrantEffectivenessState.Applied,
                    "Provider applied the grant.")
            ]);

        var statuses = await controlPlane.ListResourcePermissionGrantStatusesAsync(
            new ResourcePermissionGrantQuery(TargetResourceId: "target"));

        var status = Assert.Single(statuses);
        Assert.Equal(grant, status.Grant);
        Assert.Equal(ResourcePermissionGrantEffectivenessState.Applied, status.State);
        Assert.Equal("Provider applied the grant.", status.Detail);
        Assert.Equal("test.status", status.ProviderId);
    }

    private sealed class TestAuditSink : IAccessAuditSink
    {
        public List<AccessAuditEntry> Entries { get; } = [];
        public bool Fail { get; set; }
        public void Append(AccessAuditEntry entry)
        {
            if (Fail) throw new IOException("private storage details");
            Entries.Add(entry);
        }
    }

    [Fact]
    public async Task AuditTracksPermissionOutcomesWithoutChangingAuthorizationOrExposingInputs()
    {
        var sink = new TestAuditSink();
        var audit = new AccessAudit(sink, new("test", "production"),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AccessAudit>.Instance);
        IControlPlane Plane(ICloudShellAuthorizationService authorization) =>
            CreateControlPlaneHost([CreateResource("target", ResourceState.Running)],
                authorization: authorization, accessAudit: audit).ControlPlane;
        var principal = new ResourcePrincipalReference(ResourcePrincipalKind.User, "private-id", "private-name", "private-provider");
        var add = new GrantResourcePermissionCommand(principal, "target", "private-permission");
        var remove = new RevokeResourcePermissionCommand(principal, "target", "private-permission");
        var plane = Plane(new AllowAllAuthorizationService());
        await plane.GrantResourcePermissionAsync(add);
        await plane.GrantResourcePermissionAsync(add);
        await plane.RevokeResourcePermissionAsync(remove);
        await plane.RevokeResourcePermissionAsync(remove);
        await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            Plane(new DenyAuthorizationService()).GrantResourcePermissionAsync(add));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            plane.RevokeResourcePermissionAsync(remove, new CancellationToken(true)));

        Assert.Equal(["applied", "unchanged", "applied", "unchanged", "denied", "cancelled"],
            sink.Entries.Select(e => e.Outcome));
        Assert.Equal(["grant", "grant", "revoke", "revoke", "grant", "revoke"], sink.Entries.Select(e => e.Operation));
        Assert.All(sink.Entries.Take(5), e =>
        {
            Assert.NotNull(e.SubjectReference);
            Assert.Equal(sink.Entries[0].SubjectReference, e.SubjectReference);
            Assert.NotNull(e.PermissionReference);
            Assert.Equal("production", e.EnvironmentId);
            Assert.DoesNotContain("private-", e.ToString());
        });

        sink.Fail = true;
        await plane.GrantResourcePermissionAsync(add);
        Assert.Single(await plane.ListResourcePermissionGrantsAsync(new ResourcePermissionGrantQuery(Principal: principal)));
    }

    [Fact]
    public async Task GrantResourcePermissionAsync_AddsUserPrincipalGrant()
    {
        var principal = new ResourcePrincipalReference(
            ResourcePrincipalKind.User,
            "alice",
            "Alice Local Developer",
            "identity:dev");
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)]);

        await controlPlane.GrantResourcePermissionAsync(
            new GrantResourcePermissionCommand(
                principal,
                "target",
                CloudShellPermissions.Resources.Actions.Lifecycle));

        var grants = await controlPlane.ListResourcePermissionGrantsAsync(
            new ResourcePermissionGrantQuery(Principal: principal));
        var grant = Assert.Single(grants);
        Assert.Equal(ResourcePrincipalKind.User, grant.Principal.Kind);
        Assert.Equal("alice", grant.Principal.Id);
        Assert.Equal("Alice Local Developer", grant.Principal.DisplayName);
        Assert.Equal("identity:dev", grant.Principal.ProviderId);
        Assert.Equal("target", grant.TargetResourceId);
        Assert.Equal(CloudShellPermissions.Resources.Actions.Lifecycle, grant.Permission);
        Assert.Null(grant.ResourceIdentity);
    }

    [Fact]
    public async Task RevokeResourcePermissionAsync_RemovesDeclaredGrant()
    {
        var identity = ResourceIdentityReference.ForResource("caller", "caller-service");
        var controlPlane = CreateControlPlane(
            [
                CreateIdentityResource("caller", "caller-service"),
                CreateResource("target", ResourceState.Running)
            ],
            permissionGrants:
            [
                new ResourcePermissionGrant(
                    identity.ToPrincipal(),
                    "target",
                    CloudShellPermissions.Resources.Actions.Lifecycle)
            ]);

        await controlPlane.RevokeResourcePermissionAsync(
            new RevokeResourcePermissionCommand(
                ResourcePrincipalReference.ForResourceIdentity("caller", "caller-service"),
                "target",
                CloudShellPermissions.Resources.Actions.Lifecycle));

        Assert.Empty(await controlPlane.ListResourcePermissionGrantsAsync(
            new ResourcePermissionGrantQuery(TargetResourceId: "target")));
        var evaluation = await controlPlane.EvaluateResourcePermissionGrantAsync(
            identity,
            "target",
            CloudShellPermissions.Resources.Actions.Lifecycle);
        Assert.False(evaluation.IsAllowed);
    }

    [Fact]
    public async Task QueryResourcePrincipalsAsync_ReturnsResourceIdentitiesAndDirectoryPrincipals()
    {
        var directoryProvider = new TestResourceIdentityDirectoryProvider();
        var controlPlane = CreateControlPlane(
            [
                CreateIdentityResource("caller", "caller-service"),
                CreateResource("target", ResourceState.Running)
            ],
            identityProviders:
            [
                new ResourceIdentityProviderDefinition(
                    "identity:dev",
                    "Development Identity",
                    ResourceIdentityProviderKind.BuiltIn)
            ],
            identityDirectoryProviders: [directoryProvider]);

        var principals = await controlPlane.QueryResourcePrincipalsAsync(
            new ResourcePrincipalQuery(SearchText: "platform", Limit: 10));

        var user = Assert.Single(principals, principal =>
            principal.Reference.Kind == ResourcePrincipalKind.User);
        Assert.Equal("identity:dev", user.Reference.ProviderId);
        Assert.Equal("platform-user", user.Reference.Id);
        Assert.Equal("Platform User", user.DisplayName);
        Assert.Equal("identity:dev", directoryProvider.Requests.Single().Provider.Id);
        Assert.Equal("platform", directoryProvider.Requests.Single().Query.SearchText);
    }

    [Fact]
    public async Task QueryResourcePrincipalsAsync_CanLimitToResourceIdentityPrincipals()
    {
        var directoryProvider = new TestResourceIdentityDirectoryProvider();
        var controlPlane = CreateControlPlane(
            [
                CreateIdentityResource("caller", "caller-service"),
                CreateIdentityResource("target", "target-service")
            ],
            identityProviders:
            [
                new ResourceIdentityProviderDefinition(
                    "identity:dev",
                    "Development Identity",
                    ResourceIdentityProviderKind.BuiltIn)
            ],
            identityDirectoryProviders: [directoryProvider]);

        var principals = await controlPlane.QueryResourcePrincipalsAsync(
            new ResourcePrincipalQuery(
                Kinds: new HashSet<ResourcePrincipalKind>
                {
                    ResourcePrincipalKind.ResourceIdentity
                }));

        Assert.Equal(2, principals.Count);
        Assert.All(principals, principal =>
            Assert.Equal(ResourcePrincipalKind.ResourceIdentity, principal.Reference.Kind));
        Assert.Empty(directoryProvider.Requests);
    }

    [Fact]
    public async Task GrantResourcePermissionAsync_RequiresIdentityBinding()
    {
        var controlPlane = CreateControlPlane(
            [
                CreateResource("caller", ResourceState.Running),
                CreateResource("target", ResourceState.Running)
            ]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.GrantResourcePermissionAsync(
                new GrantResourcePermissionCommand(
                    ResourcePrincipalReference.ForResourceIdentity("caller"),
                    "target",
                    CloudShellPermissions.Resources.Actions.Lifecycle)));

        Assert.Equal(ControlPlaneErrorCodes.InvalidRequest, exception.Error.Code);
        Assert.Contains("does not have an identity binding", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProvisionResourceIdentityAsync_RequiresPermissionOnProvisioningResource()
    {
        var provisioner = new TestResourceIdentityProvisioner("identity:dev");
        var controlPlane = CreateControlPlane(
            [
                CreateResource("api", ResourceState.Running),
                CreateResource("identity:dev", ResourceState.Running)
            ],
            authorization: new ResourceScopedAuthorizationService(
                ("api", CloudShellPermissions.Resources.Manage)),
            identityProviders:
            [
                new(
                    "identity:dev",
                    "Development identity",
                    ResourceIdentityProviderKind.BuiltIn,
                    ProvisioningResourceId: "identity:dev")
            ],
            identityProvisioners: [provisioner],
            configureDeclarations: declarations => declarations.Declare(
                new TestCloudShellBuilder(),
                "test",
                "api",
                identity: new ResourceIdentityBinding("identity:dev", Name: "api-service")));

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.ProvisionResourceIdentityAsync("api"));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Equal(
            "The 'CloudShell.Identity/provisioningServices/identities/provision/action' or 'resources.manage' permission is required for resource 'identity:dev'.",
            exception.Message);
        Assert.Empty(provisioner.Requests);
    }

    [Fact]
    public async Task ProvisionResourceIdentityAsync_AllowsProvisioningResourcePermission()
    {
        var provisioner = new TestResourceIdentityProvisioner("identity:dev");
        var controlPlane = CreateControlPlane(
            [
                CreateResource("api", ResourceState.Running),
                CreateResource("identity:dev", ResourceState.Running)
            ],
            authorization: new ResourceScopedAuthorizationService(
                ("api", CloudShellPermissions.Resources.Manage),
                ("identity:dev", ResourceIdentityProvisioningOperationPermissions.ProvisionIdentities)),
            identityProviders:
            [
                new(
                    "identity:dev",
                    "Development identity",
                    ResourceIdentityProviderKind.BuiltIn,
                    ProvisioningResourceId: "identity:dev")
            ],
            identityProvisioners: [provisioner],
            configureDeclarations: declarations => declarations.Declare(
                new TestCloudShellBuilder(),
                "test",
                "api",
                identity: new ResourceIdentityBinding("identity:dev", Name: "api-service")));

        var result = await controlPlane.ProvisionResourceIdentityAsync("api");

        Assert.Equal("identity:dev", result.ProviderId);
        var request = Assert.Single(provisioner.Requests);
        Assert.Equal("identity:dev", request.Provider.Id);
        Assert.Equal("api", Assert.Single(request.Identities).Identity.ResourceId);
    }

    [Fact]
    public async Task ProvisionResourceIdentityAsync_AllowsUserResourcePermissionClaims()
    {
        var provisioner = new TestResourceIdentityProvisioner("identity:dev");
        var controlPlane = CreateControlPlane(
            [
                CreateResource("api", ResourceState.Running),
                CreateResource("identity:dev", ResourceState.Running)
            ],
            authorization: CreateClaimsAuthorization(
                CreateResourcePermissionClaim(
                    "api",
                    CloudShellPermissions.Resources.Manage),
                CreateResourcePermissionClaim(
                    "identity:dev",
                    ResourceIdentityProvisioningOperationPermissions.ProvisionIdentities)),
            identityProviders:
            [
                new(
                    "identity:dev",
                    "Development identity",
                    ResourceIdentityProviderKind.BuiltIn,
                    ProvisioningResourceId: "identity:dev")
            ],
            identityProvisioners: [provisioner],
            configureDeclarations: declarations => declarations.Declare(
                new TestCloudShellBuilder(),
                "test",
                "api",
                identity: new ResourceIdentityBinding("identity:dev", Name: "api-service")));

        var result = await controlPlane.ProvisionResourceIdentityAsync("api");

        Assert.Equal("identity:dev", result.ProviderId);
        var request = Assert.Single(provisioner.Requests);
        Assert.Equal("identity:dev", request.Provider.Id);
        Assert.Equal("api", Assert.Single(request.Identities).Identity.ResourceId);
    }

    [Theory]
    [InlineData(CloudShellPermissions.Shell.Configure, false)]
    [InlineData(CloudShellPermissions.Resources.Manage, false)]
    [InlineData(CloudShellPermissions.ControlPlane.Read, false)]
    [InlineData(CloudShellPermissions.ControlPlane.Configure, true)]
    public async Task GlobalProviderSetupRequiresControlPlaneAdministration(string permission, bool allowed)
    {
        var handler = new TestResourceIdentityProviderSetupHandler("identity:dev");
        var plane = CreateControlPlane([], authorization: new PermissionAuthorizationService(permission),
            identityProviders: [new("identity:dev", "Development identity", ResourceIdentityProviderKind.BuiltIn)],
            identityProviderSetupHandlers: [handler]);
        if (allowed)
        {
            await plane.SetupResourceIdentityProviderAsync("identity:dev");
            Assert.Single(handler.Requests);
        }
        else
        {
            await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() => plane.SetupResourceIdentityProviderAsync("identity:dev"));
            Assert.Empty(handler.Requests);
        }
    }

    [Fact]
    public async Task SetupResourceIdentityProviderAsync_RequiresPermissionOnProvisioningResource()
    {
        var setupHandler = new TestResourceIdentityProviderSetupHandler("identity:dev");
        var controlPlane = CreateControlPlane(
            [CreateResource("identity:dev", ResourceState.Running)],
            authorization: new ResourceScopedAuthorizationService(
                ("identity:dev", CloudShellPermissions.Resources.Read)),
            identityProviders:
            [
                new(
                    "identity:dev",
                    "Development identity",
                    ResourceIdentityProviderKind.BuiltIn,
                    ProvisioningResourceId: "identity:dev")
            ],
            identityProviderSetupHandlers: [setupHandler]);

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.SetupResourceIdentityProviderAsync("identity:dev"));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Equal(
            "The 'CloudShell.Identity/provisioningServices/identities/provision/action' or 'resources.manage' permission is required for resource 'identity:dev'.",
            exception.Message);
        Assert.Empty(setupHandler.Requests);
    }

    [Fact]
    public async Task SetupResourceIdentityProviderAsync_AllowsProvisioningResourcePermission()
    {
        var setupHandler = new TestResourceIdentityProviderSetupHandler("identity:dev");
        var controlPlane = CreateControlPlane(
            [CreateResource("identity:dev", ResourceState.Running)],
            authorization: new ResourceScopedAuthorizationService(
                ("identity:dev", ResourceIdentityProvisioningOperationPermissions.ProvisionIdentities)),
            identityProviders:
            [
                new(
                    "identity:dev",
                    "Development identity",
                    ResourceIdentityProviderKind.BuiltIn,
                    ProvisioningResourceId: "identity:dev")
            ],
            identityProviderSetupHandlers: [setupHandler]);

        var result = await controlPlane.SetupResourceIdentityProviderAsync("identity:dev");

        Assert.Equal("identity:dev", result.ProviderId);
        var request = Assert.Single(setupHandler.Requests);
        Assert.Equal("identity:dev", request.Provider.Id);
    }

    [Fact]
    public async Task GetResourceIdentityProvisioningStatusAsync_RequiresReadPermissionOnTargetResource()
    {
        var controlPlane = CreateControlPlane(
            [
                CreateResource("api", ResourceState.Running),
                CreateResource("identity:dev", ResourceState.Running)
            ],
            authorization: new ResourceScopedAuthorizationService(
                ("identity:dev", CloudShellPermissions.Resources.Read)),
            identityProviders:
            [
                new(
                    "identity:dev",
                    "Development identity",
                    ResourceIdentityProviderKind.BuiltIn,
                    ProvisioningResourceId: "identity:dev")
            ],
            configureDeclarations: declarations => declarations.Declare(
                new TestCloudShellBuilder(),
                "test",
                "api",
                identity: new ResourceIdentityBinding("identity:dev", Name: "api-service")));

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.GetResourceIdentityProvisioningStatusAsync("api"));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Equal(
            "The 'resources.read' or 'resources.manage' permission is required for resource 'api'.",
            exception.Message);
    }

    [Fact]
    public async Task GetResourceIdentityProvisioningStatusAsync_RequiresReadPermissionOnProvisioningResource()
    {
        var controlPlane = CreateControlPlane(
            [
                CreateResource("api", ResourceState.Running),
                CreateResource("identity:dev", ResourceState.Running)
            ],
            authorization: new ResourceScopedAuthorizationService(
                ("api", CloudShellPermissions.Resources.Read)),
            identityProviders:
            [
                new(
                    "identity:dev",
                    "Development identity",
                    ResourceIdentityProviderKind.BuiltIn,
                    ProvisioningResourceId: "identity:dev")
            ],
            configureDeclarations: declarations => declarations.Declare(
                new TestCloudShellBuilder(),
                "test",
                "api",
                identity: new ResourceIdentityBinding("identity:dev", Name: "api-service")));

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.GetResourceIdentityProvisioningStatusAsync("api"));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Equal(
            "The 'resources.read' or 'resources.manage' permission is required for resource 'identity:dev'.",
            exception.Message);
    }

    [Fact]
    public async Task GetResourceIdentityProvisioningStatusAsync_AllowsReadOnTargetAndProvisioningResource()
    {
        var controlPlane = CreateControlPlane(
            [
                CreateResource("api", ResourceState.Running),
                CreateResource("identity:dev", ResourceState.Running)
            ],
            authorization: new ResourceScopedAuthorizationService(
                ("api", CloudShellPermissions.Resources.Read),
                ("identity:dev", CloudShellPermissions.Resources.Read)),
            identityProviders:
            [
                new(
                    "identity:dev",
                    "Development identity",
                    ResourceIdentityProviderKind.BuiltIn,
                    ProvisioningResourceId: "identity:dev")
            ],
            configureDeclarations: declarations => declarations.Declare(
                new TestCloudShellBuilder(),
                "test",
                "api",
                identity: new ResourceIdentityBinding("identity:dev", Name: "api-service")));

        var result = await controlPlane.GetResourceIdentityProvisioningStatusAsync("api");

        Assert.Equal("identity:dev", result.ProviderId);
        var status = Assert.Single(result.Statuses);
        Assert.Equal("api", status.Identity.ResourceId);
        Assert.Equal("api-service", status.Identity.Name);
        Assert.Equal(ResourceIdentityProvisioningState.Unknown, status.State);
    }

    [Theory]
    [InlineData(ResourceState.Starting, ResourceActionIds.Restart)]
    [InlineData(ResourceState.Stopping, ResourceActionIds.Stop)]
    [InlineData(ResourceState.Paused, ResourceActionIds.Stop)]
    [InlineData(ResourceState.Unknown, ResourceActionIds.Start)]
    public async Task ExecuteResourceActionAsync_AllowsStateValidActions(
        ResourceState state,
        string actionId)
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane([CreateResource("target", state)], provider);

        await controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("target", actionId));

        Assert.Equal([$"target:{actionId}"], provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_StopClearsReplicaSlotStates()
    {
        var provider = new TestResourceProvider();
        var host = CreateControlPlaneHost([CreateResource("application:api", ResourceState.Running)], provider);
        host.ReplicaGroupReconciliationStore.SetRuntimeState(new ResourceReplicaSlotRuntimeState(
            "application:api",
            1,
            ResourceReplicaSlotRuntimeStatus.Materialized,
            "Replica slot 1 is materialized.",
            DateTimeOffset.UtcNow,
            ServiceId: "cloudshell-application-api",
            ReplicaGroupId: "cloudshell-application-api-replicas",
            RuntimeRevisionId: "revision-1",
            LastCompletedAt: DateTimeOffset.UtcNow,
            TriggeredBy: "tests"));
        host.ReplicaGroupReconciliationStore.Enqueue(new ResourceReplicaSlotReconciliationRequest(
            "application:api",
            2,
            "Replica slot 2 is pending repair.",
            DateTimeOffset.UtcNow,
            "tests"));

        var beforeStop = await host.ControlPlane.ListReplicaSlotStatesAsync(new ResourceReplicaSlotStateQuery(
            ResourceId: "application:api"));
        Assert.Equal(2, beforeStop.Count);

        await host.ControlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand(
            "application:api",
            ResourceActionIds.Stop));

        Assert.Empty(await host.ControlPlane.ListReplicaSlotStatesAsync(new ResourceReplicaSlotStateQuery(
            ResourceId: "application:api")));
        Assert.Empty(host.ReplicaGroupReconciliationStore.DequeuePending(10));
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_StopSuppressesReplicaSlotRepairDuringProviderShutdown()
    {
        var parent = CreateResource("application:api", ResourceState.Running);
        var service = new ResourceOrchestratorService(
            parent.Id,
            "cloudshell-application-api",
            new ResourceWorkloadConfiguration(
                ResourceWorkloadKind.ContainerImage,
                "api",
                Image: "example/api:latest",
                Replicas: 2,
                ReplicasEnabled: true));
        var provider = new TestOrchestratorServiceProvider(service);
        ControlPlaneTestHost host = null!;
        provider.OnExecuteInstanceAsync = async (context, action, cancellationToken) =>
        {
            if (action.Kind is not ResourceActionKind.Stop ||
                context.Instance.ReplicaOrdinal != 1)
            {
                return;
            }

            host.ReplicaGroupReconciliation.ObserveUnhealthyReplicaSlot(
                parent,
                2,
                "Replica disappeared while stop was tearing down the app.",
                "tests");
            await host.ReplicaGroupReconciliation.ProcessPendingAsync(cancellationToken: cancellationToken);
        };
        host = CreateControlPlaneHost([parent], provider);

        await host.ControlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand(
            parent.Id,
            ResourceActionIds.Stop));

        Assert.Contains(
            "stop:cloudshell-application-api-replica-1",
            provider.ExecutedInstanceActions);
        Assert.Contains(
            "stop:cloudshell-application-api-replica-2",
            provider.ExecutedInstanceActions);
        Assert.DoesNotContain(
            "start:cloudshell-application-api-replica-2",
            provider.ExecutedInstanceActions);
        Assert.Empty(await host.ControlPlane.ListReplicaSlotStatesAsync(new ResourceReplicaSlotStateQuery(
            ResourceId: parent.Id)));
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_DispatchesRegisteredResourceModelGraphResource()
    {
        var runtimeController = new RecordingAspNetCoreProjectRuntimeController(
            AspNetCoreProjectRuntimeStatus.Stopped);
        var graphState = new GraphResourceState(
            "graph-project-reference-api",
            AspNetCoreProjectResourceTypeProvider.ResourceTypeId,
            ProviderId: AspNetCoreProjectResourceTypeProvider.ProviderId,
            Attributes: new Dictionary<GraphResourceAttributeId, string>
            {
                [AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath] =
                    "samples/ProjectReference/Api/CloudShell.ProjectReferenceApi.csproj",
                [AspNetCoreProjectResourceTypeProvider.Attributes.ProjectArguments] =
                    "--urls http://localhost:5229",
                [AspNetCoreProjectResourceTypeProvider.Attributes.HotReload] =
                    bool.FalseString.ToLowerInvariant()
            });
        var services = new ServiceCollection();
        services.AddSingleton<IAspNetCoreProjectRuntimeController>(runtimeController);
        services.AddInMemoryResourceModelGraph([graphState]);
        services.AddDotnetAppResourceType();
        services.AddResourceModelGraphServices();
        services.AddResourceModelGraphProcedureProvider(
            ResourceModelResourceProvider.DefaultProviderId,
            "Resource model");
        using var serviceProvider = services.BuildServiceProvider();
        var provider = serviceProvider.GetRequiredService<ResourceModelGraphProcedureProvider>();
        var projectedResource = Assert.Single(provider.GetResources());
        var controlPlane = CreateControlPlane([projectedResource], provider);

        var result = await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                projectedResource.Id,
                ResourceActionIds.Start));

        Assert.Equal("Executed Start for graph-project-reference-api.", result.Message);
        Assert.Equal(
            [(graphState.EffectiveResourceId, AspNetCoreProjectResourceTypeProvider.Operations.Start)],
            runtimeController.ExecutedOperations);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_DispatchesRegisteredResourceModelGraphResourceRestartWhenRuntimeStateIsRunning()
    {
        var runtimeController = new RecordingAspNetCoreProjectRuntimeController();
        var graphState = new GraphResourceState(
            "graph-project-reference-api",
            AspNetCoreProjectResourceTypeProvider.ResourceTypeId,
            ProviderId: AspNetCoreProjectResourceTypeProvider.ProviderId,
            Attributes: new Dictionary<GraphResourceAttributeId, string>
            {
                [AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath] =
                    "samples/ProjectReference/Api/CloudShell.ProjectReferenceApi.csproj",
                [AspNetCoreProjectResourceTypeProvider.Attributes.ProjectArguments] =
                    "--urls http://localhost:5229",
                [AspNetCoreProjectResourceTypeProvider.Attributes.HotReload] =
                    bool.FalseString.ToLowerInvariant()
            });
        var services = new ServiceCollection();
        services.AddSingleton<IAspNetCoreProjectRuntimeController>(runtimeController);
        services.AddInMemoryResourceModelGraph([graphState]);
        services.AddDotnetAppResourceType();
        services.AddResourceModelGraphServices();
        services.AddResourceModelGraphProcedureProvider(
            ResourceModelResourceProvider.DefaultProviderId,
            "Resource model",
            projectionOptions: new ResourceModelResourceManagerProjectionOptions(
                StateResolver: resource =>
                    string.Equals(
                        resource.EffectiveResourceId,
                        graphState.EffectiveResourceId,
                        StringComparison.OrdinalIgnoreCase)
                        ? ResourceState.Running
                        : null));
        using var serviceProvider = services.BuildServiceProvider();
        var provider = serviceProvider.GetRequiredService<ResourceModelGraphProcedureProvider>();
        var projectedResource = Assert.Single(provider.GetResources());
        var controlPlane = CreateControlPlane([projectedResource], provider);

        var result = await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                projectedResource.Id,
                ResourceActionIds.Restart));

        Assert.Equal("Executed Restart for graph-project-reference-api.", result.Message);
        Assert.Equal(
            [(graphState.EffectiveResourceId, AspNetCoreProjectResourceTypeProvider.Operations.Restart)],
            runtimeController.ExecutedOperations);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_NotifiesResourceChanges()
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)], provider);
        var notifications = new List<ResourceChangeNotification>();
        controlPlane.ResourcesChanged += (_, notification) => notifications.Add(notification);

        await controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("target", ResourceActionIds.Stop));

        Assert.Collection(
            notifications,
            notification =>
            {
                Assert.Equal(ResourceChangeKind.ResourceActionStarted, notification.Kind);
                Assert.Equal("target", notification.ResourceId);
                Assert.Equal(ResourceActionIds.Stop, notification.ActionId);
                Assert.Contains("target", notification.Resources);
            },
            notification =>
            {
                Assert.Equal(ResourceChangeKind.ResourceActionExecuted, notification.Kind);
                Assert.Equal("target", notification.ResourceId);
                Assert.Equal(ResourceActionIds.Stop, notification.ActionId);
                Assert.Contains("target", notification.Resources);
            });
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_LogsActionAndLifecycleEventsForStop()
    {
        var provider = new TestResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents);

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Stop,
                TriggeredBy: "operator"));

        Assert.Equal(["target:stop"], provider.ExecutedActions);
        var events = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target"));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Stop) &&
            resourceEvent.TriggeredBy == "operator");
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.Stopping &&
            resourceEvent.TriggeredBy == "operator");
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.Stopped &&
            resourceEvent.TriggeredBy == "operator" &&
            resourceEvent.Message.Contains("Executed stop", StringComparison.Ordinal));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Provider.ForEvent(provider.Id, "action.executed") &&
            resourceEvent.TriggeredBy == "operator" &&
            resourceEvent.Message.Contains("Test provider executed action 'stop'.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_RecordsCauseOnLifecycleEvents()
    {
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            resourceEvents: resourceEvents);

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Restart,
                TriggeredBy: "operator",
                Cause: "Maintenance window."));

        var events = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target"));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Restart) &&
            resourceEvent.Message.Contains("Cause: Maintenance window.", StringComparison.Ordinal));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.Restarted &&
            resourceEvent.Message.Contains("Cause: Maintenance window.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_UsesAuthenticatedActorWhenTriggeredByIsOmitted()
    {
        var provider = new TestResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            httpContextAccessor: CreateHttpContextAccessor(
                new Claim(ClaimTypes.Name, "alice"),
                new Claim(ClaimTypes.NameIdentifier, "alice-id")));

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Stop));

        var events = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target"));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Stop) &&
            resourceEvent.TriggeredBy == "alice");
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.Stopped &&
            resourceEvent.TriggeredBy == "alice");
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_AuthenticatedActorOverridesClientSuppliedTriggeredBy()
    {
        var provider = new TestResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            httpContextAccessor: CreateHttpContextAccessor(new Claim(ClaimTypes.Name, "alice")));

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Stop,
                TriggeredBy: "system"));

        var events = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target"));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Stop) &&
            resourceEvent.TriggeredBy == "alice");
        Assert.DoesNotContain(events, resourceEvent => resourceEvent.TriggeredBy == "system");
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_UsesUserActorForUnauthenticatedHttpRequestWhenTriggeredByIsOmitted()
    {
        var provider = new TestResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            httpContextAccessor: CreateUnauthenticatedHttpContextAccessor());

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Stop));

        var events = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target"));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Stop) &&
            resourceEvent.TriggeredBy == "user");
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.Stopped &&
            resourceEvent.TriggeredBy == "user");
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_UnauthenticatedHttpRequestActorOverridesClientSuppliedTriggeredBy()
    {
        var provider = new TestResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            httpContextAccessor: CreateUnauthenticatedHttpContextAccessor());

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Stop,
                TriggeredBy: "system"));

        var events = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target"));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Stop) &&
            resourceEvent.TriggeredBy == "user");
        Assert.DoesNotContain(events, resourceEvent => resourceEvent.TriggeredBy == "system");
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_LeavesActorEmptyForSystemWorkWithoutRequestContext()
    {
        var provider = new TestResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents);

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Stop));

        var events = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target"));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Stop) &&
            resourceEvent.TriggeredBy is null);
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.Stopped &&
            resourceEvent.TriggeredBy is null);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_PrefersPrincipalIdentifierClaimsOverDisplayName()
    {
        var provider = new TestResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            httpContextAccessor: CreateHttpContextAccessor(
                new Claim(ClaimTypes.Name, "Alice Local Developer"),
                new Claim(ClaimTypes.Email, "alice@example.test")));

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Stop));

        var events = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target"));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Stop) &&
            resourceEvent.TriggeredBy == "alice@example.test");
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_LogsDependencyLifecycleEventsOnDependencyResource()
    {
        var provider = new TestResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [
                CreateResource("api", ResourceState.Stopped, dependsOn: ["vault"]),
                CreateResource("vault", ResourceState.Stopped)
            ],
            provider,
            resourceEvents: resourceEvents);
        var notifications = new List<ResourceChangeNotification>();
        controlPlane.ResourcesChanged += (_, notification) => notifications.Add(notification);

        await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "api",
                ResourceActionIds.Start,
                StartDependencies: true,
                TriggeredBy: "operator"));

        Assert.Equal(["vault:start", "api:start"], provider.ExecutedActions);
        Assert.Equal(
            [
                ResourceChangeKind.ResourceActionStarted,
                ResourceChangeKind.ResourceActionExecuted,
                ResourceChangeKind.ResourceActionStarted,
                ResourceChangeKind.ResourceActionExecuted
            ],
            notifications.Select(notification => notification.Kind).ToArray());
        Assert.Equal(
            ["vault", "vault", "api", "api"],
            notifications.Select(notification => notification.ResourceId!).ToArray());
        Assert.All(notifications, notification =>
        {
            Assert.Equal(ResourceActionIds.Start, notification.ActionId);
            Assert.Contains(notification.ResourceId!, notification.Resources);
        });

        var dependencyEvents = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "vault"));
        Assert.Contains(dependencyEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Start) &&
            resourceEvent.TriggeredBy == "operator" &&
            resourceEvent.Message.Contains("Dependency auto-start for api", StringComparison.Ordinal));
        Assert.Contains(dependencyEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.Starting &&
            resourceEvent.TriggeredBy == "operator" &&
            resourceEvent.Message.Contains("Dependency auto-start for api", StringComparison.Ordinal));
        Assert.Contains(dependencyEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.Started &&
            resourceEvent.TriggeredBy == "operator" &&
            resourceEvent.Message.Contains("Executed start", StringComparison.Ordinal) &&
            resourceEvent.Message.Contains("Dependency auto-start for api", StringComparison.Ordinal));

        var rootEvents = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "api"));
        Assert.Contains(rootEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Start) &&
            resourceEvent.TriggeredBy == "operator");
        Assert.Contains(rootEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.Started &&
            resourceEvent.TriggeredBy == "operator");
        Assert.DoesNotContain(rootEvents, resourceEvent =>
            resourceEvent.Message.Contains("Dependency auto-start", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_NotifiesFailedDependencyAutoStart()
    {
        var provider = new TestResourceProvider
        {
            FailedActionResourceId = "vault",
            FailureMessage = "Docker is unavailable."
        };
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [
                CreateResource("api", ResourceState.Stopped, dependsOn: ["vault"]),
                CreateResource("vault", ResourceState.Stopped)
            ],
            provider,
            resourceEvents: resourceEvents);
        var notifications = new List<ResourceChangeNotification>();
        controlPlane.ResourcesChanged += (_, notification) => notifications.Add(notification);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ExecuteResourceActionAsync(
                new ExecuteResourceActionCommand(
                    "api",
                    ResourceActionIds.Start,
                    StartDependencies: true,
                    TriggeredBy: "operator")));

        Assert.Equal(ControlPlaneErrorCodes.DependencyAutoStartFailed, exception.Error.Code);
        Assert.Contains("Reason: Docker is unavailable.", exception.Message, StringComparison.Ordinal);
        Assert.Equal(["vault:start"], provider.ExecutedActions);
        Assert.Equal(
            [
                ResourceChangeKind.ResourceActionStarted,
                ResourceChangeKind.ResourceActionFailed,
                ResourceChangeKind.ResourceActionFailed
            ],
            notifications.Select(notification => notification.Kind).ToArray());
        Assert.Equal(["vault", "vault", "api"], notifications.Select(notification => notification.ResourceId!).ToArray());
        Assert.All(notifications, notification => Assert.Equal(ResourceActionIds.Start, notification.ActionId));
        Assert.All(notifications, notification => Assert.Contains(notification.ResourceId!, notification.Resources));

        var rootEvents = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "api"));
        Assert.Contains(rootEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.StartFailed &&
            resourceEvent.Severity == ResourceSignalSeverity.Error &&
            resourceEvent.Message.Contains("A dependency could not start", StringComparison.Ordinal) &&
            resourceEvent.Message.Contains("Docker is unavailable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_NotifiesIntermediateResourceWhenTransitiveDependencyFails()
    {
        var provider = new TestResourceProvider
        {
            FailedActionResourceId = "sql",
            FailureMessage = "Docker is unavailable."
        };
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [
                CreateResource("frontend", ResourceState.Stopped, dependsOn: ["api"]),
                CreateResource("api", ResourceState.Stopped, dependsOn: ["sql"]),
                CreateResource("sql", ResourceState.Stopped)
            ],
            provider,
            resourceEvents: resourceEvents);
        var notifications = new List<ResourceChangeNotification>();
        controlPlane.ResourcesChanged += (_, notification) => notifications.Add(notification);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ExecuteResourceActionAsync(
                new ExecuteResourceActionCommand(
                    "frontend",
                    ResourceActionIds.Start,
                    StartDependencies: true,
                    TriggeredBy: "operator")));

        Assert.Equal(ControlPlaneErrorCodes.DependencyAutoStartFailed, exception.Error.Code);
        Assert.Contains("Dependency path: frontend -> api -> sql.", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Reason: Docker is unavailable.", exception.Message, StringComparison.Ordinal);
        Assert.Equal(["sql:start"], provider.ExecutedActions);
        Assert.Equal(
            [
                ResourceChangeKind.ResourceActionStarted,
                ResourceChangeKind.ResourceActionFailed,
                ResourceChangeKind.ResourceActionFailed,
                ResourceChangeKind.ResourceActionFailed
            ],
            notifications.Select(notification => notification.Kind).ToArray());
        Assert.Equal(
            ["sql", "sql", "api", "frontend"],
            notifications.Select(notification => notification.ResourceId!).ToArray());
        Assert.All(notifications, notification => Assert.Equal(ResourceActionIds.Start, notification.ActionId));

        var apiEvents = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "api"));
        Assert.Contains(apiEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForFailedAction(ResourceActionIds.Start) &&
            resourceEvent.Severity == ResourceSignalSeverity.Error &&
            resourceEvent.Message.Contains("A dependency could not start", StringComparison.Ordinal) &&
            resourceEvent.Message.Contains("Docker is unavailable", StringComparison.Ordinal));
        Assert.Contains(apiEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.StartFailed &&
            resourceEvent.Severity == ResourceSignalSeverity.Error &&
            resourceEvent.Message.Contains("A dependency could not start", StringComparison.Ordinal) &&
            resourceEvent.Message.Contains("Docker is unavailable", StringComparison.Ordinal));

        var frontendEvents = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "frontend"));
        Assert.Contains(frontendEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.StartFailed &&
            resourceEvent.Severity == ResourceSignalSeverity.Error &&
            resourceEvent.Message.Contains("A dependency could not start", StringComparison.Ordinal) &&
            resourceEvent.Message.Contains("Docker is unavailable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_UsesDisplayNamesInDependencyAutoStartFailures()
    {
        var provider = new TestResourceProvider
        {
            FailedActionResourceId = "application:sql",
            FailureMessage = "Docker is unavailable."
        };
        var controlPlane = CreateControlPlane(
            [
                CreateResource(
                    "application:frontend",
                    ResourceState.Stopped,
                    dependsOn: ["application:api"],
                    name: "frontend",
                    displayName: "Frontend"),
                CreateResource(
                    "application:api",
                    ResourceState.Stopped,
                    dependsOn: ["application:sql"],
                    name: "api",
                    displayName: "API"),
                CreateResource(
                    "application:sql",
                    ResourceState.Stopped,
                    name: "sql",
                    displayName: "SQL Server")
            ],
            provider);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ExecuteResourceActionAsync(
                new ExecuteResourceActionCommand(
                    "application:frontend",
                    ResourceActionIds.Start,
                    StartDependencies: true,
                    TriggeredBy: "operator")));

        Assert.Equal(ControlPlaneErrorCodes.DependencyAutoStartFailed, exception.Error.Code);
        Assert.Contains(
            "Could not auto-start dependency 'SQL Server (sql)' for resource 'Frontend (frontend)'.",
            exception.Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "Dependency path: Frontend (frontend) -> API (api) -> SQL Server (sql).",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_CanWarnAndContinueWhenDependencyAutoStartFails()
    {
        var provider = new TestResourceProvider
        {
            FailedActionResourceId = "vault",
            FailureMessage = "Docker is unavailable."
        };
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [
                CreateResource("api", ResourceState.Stopped, dependsOn: ["vault"]),
                CreateResource("vault", ResourceState.Stopped)
            ],
            provider,
            resourceEvents: resourceEvents);
        var notifications = new List<ResourceChangeNotification>();
        controlPlane.ResourcesChanged += (_, notification) => notifications.Add(notification);

        var result = await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "api",
                ResourceActionIds.Start,
                StartDependencies: true,
                TriggeredBy: "operator",
                DependencyStartFailureBehavior: DependencyStartFailureBehavior.WarnAndContinue));

        Assert.Equal(["vault:start", "api:start"], provider.ExecutedActions);
        Assert.Contains("Executed start.", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Dependency auto-start warning", result.Message, StringComparison.Ordinal);
        var signal = Assert.Single(result.Signals);
        Assert.Equal(ResourceSignalSeverity.Warning, signal.Severity);
        Assert.Contains("Dependency auto-start warning", signal.Message, StringComparison.Ordinal);
        Assert.Contains("Docker is unavailable", signal.Message, StringComparison.Ordinal);
        Assert.Equal(
            [
                ResourceChangeKind.ResourceActionStarted,
                ResourceChangeKind.ResourceActionFailed,
                ResourceChangeKind.ResourceActionStarted,
                ResourceChangeKind.ResourceActionExecuted
            ],
            notifications.Select(notification => notification.Kind).ToArray());
        Assert.Equal(["vault", "vault", "api", "api"], notifications.Select(notification => notification.ResourceId!).ToArray());

        var rootEvents = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "api"));
        Assert.Contains(rootEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Start) &&
            resourceEvent.Severity == ResourceSignalSeverity.Warning &&
            resourceEvent.Message.Contains("Dependency auto-start warning", StringComparison.Ordinal) &&
            resourceEvent.Message.Contains("Docker is unavailable", StringComparison.Ordinal));
        Assert.DoesNotContain(rootEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.StartFailed);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_TreatsLifecycleLessDependencyAsAlreadyAvailable()
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane(
            [
                CreateResource("api", ResourceState.Stopped, dependsOn: ["graph-sample"]),
                CreateResource("graph-sample", ResourceState.Stopped, actions: []) with
                {
                    State = null
                }
            ],
            provider);

        var result = await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "api",
                ResourceActionIds.Start,
                StartDependencies: true,
                TriggeredBy: "operator"));

        Assert.Equal(["api:start"], provider.ExecutedActions);
        Assert.Contains("Executed start.", result.Message, StringComparison.Ordinal);
        Assert.Empty(result.Signals);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_WarnsWhenTransitiveDependencyOfRunningDependencyFails()
    {
        var provider = new TestResourceProvider
        {
            FailedActionResourceId = "sql",
            FailureMessage = "Docker is unavailable."
        };
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [
                CreateResource("frontend", ResourceState.Stopped, dependsOn: ["api"]),
                CreateResource("api", ResourceState.Running, dependsOn: ["sql"]),
                CreateResource("sql", ResourceState.Stopped)
            ],
            provider,
            resourceEvents: resourceEvents);
        var notifications = new List<ResourceChangeNotification>();
        controlPlane.ResourcesChanged += (_, notification) => notifications.Add(notification);

        var result = await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "frontend",
                ResourceActionIds.Start,
                StartDependencies: true,
                TriggeredBy: "operator",
                DependencyStartFailureBehavior: DependencyStartFailureBehavior.WarnAndContinue));

        Assert.Equal(["sql:start", "frontend:start"], provider.ExecutedActions);
        Assert.Contains("Executed start.", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Dependency auto-start warning", result.Message, StringComparison.Ordinal);
        var signal = Assert.Single(result.Signals);
        Assert.Equal(ResourceSignalSeverity.Warning, signal.Severity);
        Assert.Contains("Dependency auto-start warning", signal.Message, StringComparison.Ordinal);
        Assert.Contains("Docker is unavailable", signal.Message, StringComparison.Ordinal);
        Assert.Equal(
            [
                ResourceChangeKind.ResourceActionStarted,
                ResourceChangeKind.ResourceActionFailed,
                ResourceChangeKind.ResourceActionStarted,
                ResourceChangeKind.ResourceActionExecuted
            ],
            notifications.Select(notification => notification.Kind).ToArray());
        Assert.Equal(
            ["sql", "sql", "frontend", "frontend"],
            notifications.Select(notification => notification.ResourceId!).ToArray());

        var rootEvents = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "frontend"));
        Assert.Contains(rootEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Actions.ForAction(ResourceActionIds.Start) &&
            resourceEvent.Severity == ResourceSignalSeverity.Warning &&
            resourceEvent.Message.Contains("Dependency auto-start warning", StringComparison.Ordinal) &&
            resourceEvent.Message.Contains("Docker is unavailable", StringComparison.Ordinal));
        Assert.DoesNotContain(rootEvents, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.StartFailed);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_BlocksStopWhenRunningDependentsExist()
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane(
            [
                CreateResource("target", ResourceState.Running),
                CreateResource("dependent", ResourceState.Running, dependsOn: ["target"])
            ],
            provider);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("target", ResourceActionIds.Stop)));

        Assert.Equal(ControlPlaneErrorCodes.DependentResourcesRunning, exception.Error.Code);
        Assert.Contains("depend on this resource", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(provider.ExecutedActions);
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_DoesNotBlockStopForPausedDependents()
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane(
            [
                CreateResource("target", ResourceState.Running),
                CreateResource("dependent", ResourceState.Paused, dependsOn: ["target"])
            ],
            provider);

        await controlPlane.ExecuteResourceActionAsync(new ExecuteResourceActionCommand("target", ResourceActionIds.Stop));

        Assert.Equal(["target:stop"], provider.ExecutedActions);
    }

    [Fact]
    public async Task SetResourceRecoveryPolicyAsync_StoresNormalizedPolicy()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);
        var policy = new ResourceRecoveryPolicy(
            Enabled: true,
            ProbeName: " alive ",
            FailureThreshold: 0,
            InitialBackoffSeconds: 30,
            MaxBackoffSeconds: 10,
            BackoffMultiplier: 0.5,
            MaxAttempts: 0);

        var saved = await controlPlane.SetResourceRecoveryPolicyAsync("target", policy);
        var loaded = await controlPlane.GetResourceRecoveryPolicyAsync("target");

        Assert.True(saved.Enabled);
        Assert.Equal("alive", saved.ProbeName);
        Assert.Equal(1, saved.FailureThreshold);
        Assert.Equal(30, saved.InitialBackoffSeconds);
        Assert.Equal(30, saved.MaxBackoffSeconds);
        Assert.Equal(1, saved.BackoffMultiplier);
        Assert.Equal(1, saved.MaxAttempts);
        Assert.Equal(saved, loaded);
    }

    [Fact]
    public void InMemoryResourceRecoveryStore_GetPolicies_ReturnsPolicySnapshot()
    {
        var store = new InMemoryResourceRecoveryStore();
        store.SetPolicy("enabled", new ResourceRecoveryPolicy(Enabled: true));
        store.SetPolicy("disabled", ResourceRecoveryPolicy.Disabled);

        var policies = store.GetPolicies();
        store.ClearPolicy("enabled");

        Assert.Equal(2, policies.Count);
        Assert.True(policies["enabled"].Enabled);
        Assert.False(policies["disabled"].Enabled);
    }

    [Fact]
    public async Task GetResourceRecoveryStatusAsync_ReturnsPolicyState()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var disabled = await controlPlane.GetResourceRecoveryStatusAsync("target");
        await controlPlane.SetResourceRecoveryPolicyAsync("target", new ResourceRecoveryPolicy(Enabled: true));
        var enabled = await controlPlane.GetResourceRecoveryStatusAsync("target");

        Assert.NotNull(disabled);
        Assert.Equal(ResourceRecoveryState.Disabled, disabled.State);
        Assert.NotNull(enabled);
        Assert.Equal(ResourceRecoveryState.WaitingForSignal, enabled.State);
    }

    [Fact]
    public async Task GetResourceRecoveryPolicyAsync_ReturnsDeclaredResourcePolicy()
    {
        var resource = CreateResource(
            "target",
            ResourceState.Running,
            recoveryPolicies:
            [
                new ResourceRecoveryPolicy(
                    Enabled: true,
                    FailureThreshold: 2,
                    MaxAttempts: 4)
            ]);
        var controlPlane = CreateControlPlane([resource]);

        var policy = await controlPlane.GetResourceRecoveryPolicyAsync("target");
        var status = await controlPlane.GetResourceRecoveryStatusAsync("target");

        Assert.NotNull(policy);
        Assert.True(policy.Enabled);
        Assert.Equal(2, policy.FailureThreshold);
        Assert.Equal(4, policy.MaxAttempts);
        Assert.NotNull(status);
        Assert.Equal(ResourceRecoveryState.WaitingForSignal, status.State);
        Assert.Equal(2, status.Policy.FailureThreshold);
    }

    [Fact]
    public async Task ClearResourceRecoveryPolicyAsync_RemovesPolicy()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        await controlPlane.SetResourceRecoveryPolicyAsync("target", new ResourceRecoveryPolicy(Enabled: true));
        await controlPlane.ClearResourceRecoveryPolicyAsync("target");

        Assert.Null(await controlPlane.GetResourceRecoveryPolicyAsync("target"));
        var status = await controlPlane.GetResourceRecoveryStatusAsync("target");
        Assert.NotNull(status);
        Assert.Equal(ResourceRecoveryState.Disabled, status.State);
    }

    [Fact]
    public async Task ListResourcesAsync_ProjectsRunningResourceAsDegradedWhenLivenessIsUnhealthy()
    {
        var resource = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Not alive")]);

        await controlPlane.RefreshResourceHealthAsync("target");
        await controlPlane.RefreshResourceHealthAsync("target");
        await controlPlane.RefreshResourceHealthAsync("target");

        var projected = Assert.Single(await controlPlane.ListResourcesAsync());
        var loaded = await controlPlane.GetResourceAsync("target");

        Assert.Equal(ResourceState.Degraded, projected.State);
        Assert.NotNull(loaded);
        Assert.Equal(ResourceState.Degraded, loaded.State);
    }

    [Fact]
    public async Task ListResourcesAsync_KeepsRunningBeforeLivenessFailureThreshold()
    {
        var resource = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Not alive")]);

        await controlPlane.RefreshResourceHealthAsync("target");

        var projected = Assert.Single(await controlPlane.ListResourcesAsync());

        Assert.Equal(ResourceState.Running, projected.State);
    }

    [Fact]
    public async Task ListResourcesAsync_DoesNotProjectGenericHealthFailureAsDegraded()
    {
        var resource = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks =
            [
                new ResourceHealthCheck(
                    new ResourceProbeSource("test"),
                    ResourceProbeType.Health,
                    "health")
            ]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Not healthy")]);

        await controlPlane.RefreshResourceHealthAsync("target");
        await controlPlane.RefreshResourceHealthAsync("target");
        await controlPlane.RefreshResourceHealthAsync("target");

        var projected = Assert.Single(await controlPlane.ListResourcesAsync());

        Assert.Equal(ResourceState.Running, projected.State);
    }

    [Fact]
    public async Task ListResourcesAsync_ContinuesEvaluatingLivenessForDegradedResource()
    {
        var evaluator = new StaticProbeEvaluator(ResourceHealthStatus.Healthy, "Alive");
        var resource = CreateResource("target", ResourceState.Degraded) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            probeEvaluators: [evaluator]);

        await controlPlane.RefreshResourceHealthAsync("target");

        var summary = await controlPlane.GetResourceHealthAsync("target");

        Assert.Equal(1, evaluator.CallCount);
        Assert.NotNull(summary);
        Assert.Equal(ResourceHealthStatus.Healthy, summary.Status);
    }

    [Fact]
    public async Task ListResourcesAsync_KeepsStoppedResourceStoppedWhenLivenessIsUnhealthy()
    {
        var evaluator = new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Not alive");
        var resource = CreateResource("target", ResourceState.Stopped) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            probeEvaluators: [evaluator]);

        Assert.Null(await controlPlane.RefreshResourceHealthAsync("target"));
        Assert.Empty(await controlPlane.RefreshResourceHealthAsync());

        var projected = Assert.Single(await controlPlane.ListResourcesAsync());
        var health = await controlPlane.ListResourceHealthAsync();

        Assert.Equal(ResourceState.Stopped, projected.State);
        Assert.Equal(0, evaluator.CallCount);
        Assert.Empty(health);
        Assert.Null(await controlPlane.GetResourceHealthAsync("target"));
    }

    [Fact]
    public async Task ListResourceHealthAsync_DoesNotProbeUnknownLifecycleResource()
    {
        var evaluator = new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Not healthy");
        var resource = CreateResource("target", ResourceState.Unknown) with
        {
            HealthChecks =
            [
                new ResourceHealthCheck(
                    new ResourceProbeSource("test"),
                    ResourceProbeType.Health,
                    "health"),
                CreateLivenessCheck()
            ]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            probeEvaluators: [evaluator]);

        Assert.Empty(await controlPlane.RefreshResourceHealthAsync());
        Assert.Empty(await controlPlane.ListResourceHealthAsync());

        var projected = Assert.Single(await controlPlane.ListResourcesAsync());

        Assert.Equal(ResourceState.Unknown, projected.State);
        Assert.Equal(0, evaluator.CallCount);
        Assert.Null(await controlPlane.GetResourceHealthAsync("target"));
    }

    [Fact]
    public async Task ListResourcesAsync_ProjectsRunningResourceAsStoppedWhenLivenessDoesNotRespond()
    {
        var resource = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            probeEvaluators:
            [
                new StaticProbeEvaluator(
                    ResourceHealthStatus.Unhealthy,
                    "No response",
                    ResourceHealthCheckOutcome.NoResponse)
            ]);

        await controlPlane.RefreshResourceHealthAsync("target");
        await controlPlane.RefreshResourceHealthAsync("target");
        await controlPlane.RefreshResourceHealthAsync("target");

        var projected = Assert.Single(await controlPlane.ListResourcesAsync());
        var loaded = await controlPlane.GetResourceAsync("target");

        Assert.Equal(ResourceState.Stopped, projected.State);
        Assert.NotNull(loaded);
        Assert.Equal(ResourceState.Stopped, loaded.State);
    }

    [Fact]
    public async Task RefreshResourceHealthAsync_AggregatesRuntimeChildHealthForParentResource()
    {
        var parent = CreateResource("application:api", ResourceState.Running);
        var replica1 = CreateRuntimeReplicaResource(parent.Id, 1) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var replica2 = CreateRuntimeReplicaResource(parent.Id, 2) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [parent, replica1, replica2],
            probeEvaluators:
            [
                new ResourceSpecificProbeEvaluator(
                    new Dictionary<string, ResourceHealthStatus>(StringComparer.OrdinalIgnoreCase)
                    {
                        [replica1.Id] = ResourceHealthStatus.Healthy,
                        [replica2.Id] = ResourceHealthStatus.Unhealthy
                    })
            ]);

        var summary = await controlPlane.RefreshResourceHealthAsync(parent.Id);

        Assert.NotNull(summary);
        Assert.Equal(parent.Id, summary.ResourceId);
        Assert.Equal(ResourceHealthStatus.Unhealthy, summary.Status);
        var result = Assert.Single(summary.Checks);
        Assert.Equal(ResourceProbeType.Liveness, result.Check.Type);
        Assert.Equal("alive", result.Check.Name);
        Assert.Equal(ResourceHealthStatus.Unhealthy, result.Status);
        Assert.Equal(2, result.ScopeObservations.Count);
        Assert.Contains(result.ScopeObservations, observation =>
            observation.ResourceId == replica1.Id &&
            observation.Status == ResourceHealthStatus.Healthy &&
            observation.ObservationAttributes[ResourceAttributeNames.RuntimeReplicaOrdinal] == "1");
        Assert.Contains(result.ScopeObservations, observation =>
            observation.ResourceId == replica2.Id &&
            observation.Status == ResourceHealthStatus.Unhealthy &&
            observation.ObservationAttributes[ResourceAttributeNames.RuntimeReplicaOrdinal] == "2");
    }

    [Fact]
    public async Task RefreshResourceHealthAsync_QueuesUnhealthyReplicaSlotWhenParentIsAlreadyDegraded()
    {
        var parent = CreateResource("application:api", ResourceState.Running);
        var replica1 = CreateRuntimeReplicaResource(parent.Id, 1) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var replica2 = CreateRuntimeReplicaResource(parent.Id, 2) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var provider = new TestOrchestratorServiceProvider(new ResourceOrchestratorService(
            parent.Id,
            "cloudshell-application-api",
            new ResourceWorkloadConfiguration(
                ResourceWorkloadKind.ContainerImage,
                "api",
                Image: "example/api:latest",
                Replicas: 2,
                ReplicasEnabled: true),
            Ports: [new ServicePort("http", 8080, 5092, "http")]));
        var host = CreateControlPlaneHost(
            [parent, replica1, replica2],
            provider,
            probeEvaluators:
            [
                new ResourceSpecificProbeEvaluator(
                    new Dictionary<string, ResourceHealthStatus>(StringComparer.OrdinalIgnoreCase)
                    {
                        [replica1.Id] = ResourceHealthStatus.Healthy,
                        [replica2.Id] = ResourceHealthStatus.Unhealthy
                    })
            ]);

        await host.ControlPlane.RefreshResourceHealthAsync(parent.Id);
        await host.ControlPlane.RefreshResourceHealthAsync(parent.Id);
        await host.ControlPlane.RefreshResourceHealthAsync(parent.Id);
        provider.ExecutedInstanceActions.Clear();
        provider.PreparedActions.Clear();

        await host.ControlPlane.RefreshResourceHealthAsync(parent.Id);

        Assert.Empty(provider.ExecutedInstanceActions);
        var observedState = Assert.Single(await host.ControlPlane.ListReplicaSlotStatesAsync(
            new ResourceReplicaSlotStateQuery(ResourceId: parent.Id, SlotOrdinal: 2)));
        Assert.Equal(ResourceReplicaSlotReconciliationStatus.Unhealthy, observedState.Status);
        Assert.Equal(0, observedState.AttemptCount);

        await host.ReplicaGroupReconciliation.ProcessPendingAsync();

        Assert.Contains(
            "stop:cloudshell-application-api-replica-2",
            provider.ExecutedInstanceActions);
        Assert.Contains(
            "start:cloudshell-application-api-replica-2",
            provider.ExecutedInstanceActions);
        var routingContext = Assert.Single(provider.ReconciledRoutingContexts);
        Assert.Equal("cloudshell-application-api-replicas", routingContext.ReplicaGroup?.Id);
        Assert.Empty(provider.PreparedActions);
        var repairedState = Assert.Single(await host.ControlPlane.ListReplicaSlotStatesAsync(
            new ResourceReplicaSlotStateQuery(
                ResourceId: parent.Id,
                SlotOrdinal: 2,
                Status: ResourceReplicaSlotReconciliationStatus.Repaired)));
        Assert.Equal(1, repairedState.AttemptCount);
        Assert.Contains("Replaced replica group", repairedState.LastResult, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshResourceHealthAsync_QueuesUnresolvedReplicaSlotWhenParentIsAlreadyDegraded()
    {
        var parent = CreateResource("application:api", ResourceState.Running);
        var replica1 = CreateRuntimeReplicaResource(parent.Id, 1) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var replica2 = CreateRuntimeReplicaResource(parent.Id, 2) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var provider = new TestOrchestratorServiceProvider(new ResourceOrchestratorService(
            parent.Id,
            "cloudshell-application-api",
            new ResourceWorkloadConfiguration(
                ResourceWorkloadKind.ContainerImage,
                "api",
                Image: "example/api:latest",
                Replicas: 2,
                ReplicasEnabled: true)));
        var host = CreateControlPlaneHost(
            [parent, replica1, replica2],
            provider,
            probeEvaluators:
            [
                new ResourceSpecificProbeEvaluator(
                    new Dictionary<string, ResourceHealthStatus>(StringComparer.OrdinalIgnoreCase)
                    {
                        [replica1.Id] = ResourceHealthStatus.Healthy,
                        [replica2.Id] = ResourceHealthStatus.Unhealthy
                    },
                    new Dictionary<string, ResourceHealthCheckOutcome>(StringComparer.OrdinalIgnoreCase)
                    {
                        [replica2.Id] = ResourceHealthCheckOutcome.Unresolved
                    })
            ]);

        await host.ControlPlane.RefreshResourceHealthAsync(parent.Id);
        await host.ControlPlane.RefreshResourceHealthAsync(parent.Id);
        await host.ControlPlane.RefreshResourceHealthAsync(parent.Id);
        provider.ExecutedInstanceActions.Clear();
        provider.PreparedActions.Clear();

        await host.ControlPlane.RefreshResourceHealthAsync(parent.Id);

        Assert.Empty(provider.ExecutedInstanceActions);
        var observedState = Assert.Single(await host.ControlPlane.ListReplicaSlotStatesAsync(
            new ResourceReplicaSlotStateQuery(ResourceId: parent.Id, SlotOrdinal: 2)));
        Assert.Equal(ResourceReplicaSlotReconciliationStatus.Unhealthy, observedState.Status);
        Assert.Equal(0, observedState.AttemptCount);

        await host.ReplicaGroupReconciliation.ProcessPendingAsync();

        Assert.Contains(
            "stop:cloudshell-application-api-replica-2",
            provider.ExecutedInstanceActions);
        Assert.Contains(
            "start:cloudshell-application-api-replica-2",
            provider.ExecutedInstanceActions);
        var repairedState = Assert.Single(await host.ControlPlane.ListReplicaSlotStatesAsync(
            new ResourceReplicaSlotStateQuery(
                ResourceId: parent.Id,
                SlotOrdinal: 2,
                Status: ResourceReplicaSlotReconciliationStatus.Repaired)));
        Assert.Equal(1, repairedState.AttemptCount);
    }

    [Fact]
    public async Task ProcessPendingAsync_QueuesMissingMaterializedReplicaSlotFromDeploymentState()
    {
        var parent = CreateResource("application:api", ResourceState.Running);
        var replica1 = CreateRuntimeReplicaResource(parent.Id, 1) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var service = new ResourceOrchestratorService(
            parent.Id,
            "cloudshell-application-api",
            new ResourceWorkloadConfiguration(
                ResourceWorkloadKind.ContainerImage,
                "api",
                Image: "example/api:latest",
                Replicas: 2,
                ReplicasEnabled: true),
            Ports: [new ServicePort("http", 8080, 5092, "http")]);
        var deployment = new ResourceOrchestratorDeployment(
            "cloudshell-application-api-deployment",
            "default",
            parent.Id,
            service.Name,
            "revision-1",
            new ResourceOrchestratorDeploymentSpec(service, "revision-1"),
            ResourceOrchestratorDeploymentStatus.Active);
        var replicaGroup = ResourceOrchestratorReplicaGroups.CreateDefaultReplicaGroup(service);
        var deploymentStore = new InMemoryResourceOrchestratorDeploymentStore();
        var revision = deploymentStore.CreateRevision(
            deployment,
            DateTimeOffset.UtcNow,
            ResourceOrchestratorRevisionStatus.Active,
            replicaGroup);
        deploymentStore.RecordApplying(deployment, DateTimeOffset.UtcNow, triggeredBy: "user");
        deploymentStore.RecordApplied(
            deployment,
            revision,
            DateTimeOffset.UtcNow,
            "Applied deployment.",
            triggeredBy: "user");
        var provider = new TestOrchestratorServiceProvider(service);
        var host = CreateControlPlaneHost(
            [parent, replica1],
            provider,
            materializationProviders: [new StaticReplicaSlotMaterializationProvider(new HashSet<int> { 1 })],
            deploymentStore: deploymentStore);

        await host.ReplicaGroupReconciliation.ProcessPendingAsync();

        Assert.Contains(
            "stop:cloudshell-application-api-replica-2",
            provider.ExecutedInstanceActions);
        Assert.Contains(
            "start:cloudshell-application-api-replica-2",
            provider.ExecutedInstanceActions);
        var routingContext = Assert.Single(provider.ReconciledRoutingContexts);
        var routingBinding = Assert.Single(routingContext.ServiceRoutingBindings);
        Assert.Equal(replicaGroup.Id, routingBinding.ReplicaGroupName);
        var repairedState = Assert.Single(await host.ControlPlane.ListReplicaSlotStatesAsync(
            new ResourceReplicaSlotStateQuery(
                ResourceId: parent.Id,
                SlotOrdinal: 2,
                Status: ResourceReplicaSlotReconciliationStatus.Repaired)));
        Assert.Equal(1, repairedState.AttemptCount);
    }

    [Fact]
    public async Task ProcessPendingAsync_DoesNotQueueMissingMaterializedReplicaSlotWhenResourceIsStopping()
    {
        var parent = CreateResource("application:api", ResourceState.Stopping);
        var replica1 = CreateRuntimeReplicaResource(parent.Id, 1) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var service = new ResourceOrchestratorService(
            parent.Id,
            "cloudshell-application-api",
            new ResourceWorkloadConfiguration(
                ResourceWorkloadKind.ContainerImage,
                "api",
                Image: "example/api:latest",
                Replicas: 2,
                ReplicasEnabled: true));
        var deployment = new ResourceOrchestratorDeployment(
            "cloudshell-application-api-deployment",
            "default",
            parent.Id,
            service.Name,
            "revision-1",
            new ResourceOrchestratorDeploymentSpec(service, "revision-1"),
            ResourceOrchestratorDeploymentStatus.Active);
        var replicaGroup = ResourceOrchestratorReplicaGroups.CreateDefaultReplicaGroup(service);
        var deploymentStore = new InMemoryResourceOrchestratorDeploymentStore();
        var revision = deploymentStore.CreateRevision(
            deployment,
            DateTimeOffset.UtcNow,
            ResourceOrchestratorRevisionStatus.Active,
            replicaGroup);
        deploymentStore.RecordApplying(deployment, DateTimeOffset.UtcNow, triggeredBy: "user");
        deploymentStore.RecordApplied(
            deployment,
            revision,
            DateTimeOffset.UtcNow,
            "Applied deployment.",
            triggeredBy: "user");
        var provider = new TestOrchestratorServiceProvider(service);
        var host = CreateControlPlaneHost(
            [parent, replica1],
            provider,
            materializationProviders: [new StaticReplicaSlotMaterializationProvider(new HashSet<int> { 1 })],
            deploymentStore: deploymentStore);

        await host.ReplicaGroupReconciliation.ProcessPendingAsync();

        Assert.DoesNotContain(
            "stop:cloudshell-application-api-replica-2",
            provider.ExecutedInstanceActions);
        Assert.DoesNotContain(
            "start:cloudshell-application-api-replica-2",
            provider.ExecutedInstanceActions);
        Assert.Empty(await host.ControlPlane.ListReplicaSlotStatesAsync(new ResourceReplicaSlotStateQuery(
            ResourceId: parent.Id,
            SlotOrdinal: 2)));
    }

    [Fact]
    public async Task ListResourcesAsync_ProjectsParentAsDegradedWhenRuntimeChildLivenessFails()
    {
        var parent = CreateResource("application:api", ResourceState.Running);
        var replica1 = CreateRuntimeReplicaResource(parent.Id, 1) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var replica2 = CreateRuntimeReplicaResource(parent.Id, 2) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [parent, replica1, replica2],
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Replica is unhealthy")]);

        await controlPlane.RefreshResourceHealthAsync(parent.Id);
        await controlPlane.RefreshResourceHealthAsync(parent.Id);
        await controlPlane.RefreshResourceHealthAsync(parent.Id);

        var projected = (await controlPlane.ListResourcesAsync())
            .Single(resource => resource.Id == parent.Id);

        Assert.Equal(ResourceState.Degraded, projected.State);
    }

    [Fact]
    public async Task ListResourcesAsync_ProjectsParentAsDegradedWhenOnlySomeRuntimeChildrenDoNotRespond()
    {
        var parent = CreateResource("application:api", ResourceState.Running);
        var replica1 = CreateRuntimeReplicaResource(parent.Id, 1) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var replica2 = CreateRuntimeReplicaResource(parent.Id, 2) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [parent, replica1, replica2],
            probeEvaluators:
            [
                new ResourceSpecificProbeEvaluator(
                    new Dictionary<string, ResourceHealthStatus>(StringComparer.OrdinalIgnoreCase)
                    {
                        [replica1.Id] = ResourceHealthStatus.Healthy,
                        [replica2.Id] = ResourceHealthStatus.Unhealthy
                    },
                    new Dictionary<string, ResourceHealthCheckOutcome>(StringComparer.OrdinalIgnoreCase)
                    {
                        [replica2.Id] = ResourceHealthCheckOutcome.NoResponse
                    })
            ]);

        await controlPlane.RefreshResourceHealthAsync(parent.Id);
        await controlPlane.RefreshResourceHealthAsync(parent.Id);
        await controlPlane.RefreshResourceHealthAsync(parent.Id);

        var projected = (await controlPlane.ListResourcesAsync())
            .Single(resource => resource.Id == parent.Id);
        var loaded = await controlPlane.GetResourceAsync(parent.Id);

        Assert.Equal(ResourceState.Degraded, projected.State);
        Assert.NotNull(loaded);
        Assert.Equal(ResourceState.Degraded, loaded.State);
    }

    [Fact]
    public async Task ListResourcesAsync_ProjectsParentAsDegradedWhenAllRuntimeChildrenDoNotRespond()
    {
        var resourceEvents = new InMemoryResourceEventStore();
        var parent = CreateResource("application:api", ResourceState.Running);
        var replica1 = CreateRuntimeReplicaResource(parent.Id, 1) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var replica2 = CreateRuntimeReplicaResource(parent.Id, 2) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [parent, replica1, replica2],
            probeEvaluators:
            [
                new StaticProbeEvaluator(
                    ResourceHealthStatus.Unhealthy,
                    "Connection refused.",
                    ResourceHealthCheckOutcome.NoResponse)
            ],
            resourceEvents: resourceEvents);

        await controlPlane.RefreshResourceHealthAsync(parent.Id);
        await controlPlane.RefreshResourceHealthAsync(parent.Id);
        await controlPlane.RefreshResourceHealthAsync(parent.Id);

        var projected = (await controlPlane.ListResourcesAsync())
            .Single(resource => resource.Id == parent.Id);
        var resourceEvent = Assert.Single(resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: parent.Id)));

        Assert.Equal(ResourceState.Degraded, projected.State);
        Assert.Equal(ResourceEventTypes.Events.Lifecycle.Degraded, resourceEvent.EventType);
        Assert.Equal(ResourceSignalSeverity.Warning, resourceEvent.Severity);
        Assert.Contains("Resource degraded", resourceEvent.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshResourceHealthAsync_RecordsDegradedEventWhenLivenessFailureThresholdIsReached()
    {
        var resourceEvents = new InMemoryResourceEventStore();
        var resource = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Not alive")],
            resourceEvents: resourceEvents);

        await controlPlane.RefreshResourceHealthAsync("target");
        await controlPlane.RefreshResourceHealthAsync("target");

        Assert.Empty(resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target")));

        await controlPlane.RefreshResourceHealthAsync("target");

        var resourceEvent = Assert.Single(resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target")));
        Assert.Equal(ResourceEventTypes.Events.Lifecycle.Degraded, resourceEvent.EventType);
        Assert.Equal("liveness", resourceEvent.TriggeredBy);
        Assert.Equal(ResourceSignalSeverity.Warning, resourceEvent.Severity);
        Assert.Contains("Resource degraded", resourceEvent.Message, StringComparison.Ordinal);
        Assert.Contains("Not alive", resourceEvent.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshResourceHealthAsync_RecordsStoppedUnexpectedlyEventWhenLivenessDoesNotRespondAfterThreshold()
    {
        var resourceEvents = new InMemoryResourceEventStore();
        var resource = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            probeEvaluators:
            [
                new StaticProbeEvaluator(
                    ResourceHealthStatus.Unhealthy,
                    "No response",
                    ResourceHealthCheckOutcome.NoResponse)
            ],
            resourceEvents: resourceEvents);

        await controlPlane.RefreshResourceHealthAsync("target");
        await controlPlane.RefreshResourceHealthAsync("target");
        await controlPlane.RefreshResourceHealthAsync("target");

        var resourceEvent = Assert.Single(resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target")));
        Assert.Equal(ResourceEventTypes.Events.Lifecycle.StoppedUnexpectedly, resourceEvent.EventType);
        Assert.Equal("liveness", resourceEvent.TriggeredBy);
        Assert.Equal(ResourceSignalSeverity.Error, resourceEvent.Severity);
        Assert.Contains("Resource stopped unexpectedly", resourceEvent.Message, StringComparison.Ordinal);
        Assert.Contains("No response", resourceEvent.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshResourceRecoveryAsync_TracksFailedLivenessBeforeThreshold()
    {
        var provider = new TestResourceProvider();
        var resource = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            provider,
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Not alive")]);

        await controlPlane.SetResourceRecoveryPolicyAsync(
            "target",
            new ResourceRecoveryPolicy(Enabled: true, FailureThreshold: 2));

        var status = await controlPlane.RefreshResourceRecoveryAsync("target");

        Assert.NotNull(status);
        Assert.Equal(ResourceRecoveryState.Failing, status.State);
        Assert.Equal(1, status.ConsecutiveFailures);
        Assert.Equal(0, status.AttemptCount);
        Assert.Empty(provider.ExecutedActions);
    }

    [Fact]
    public async Task RefreshResourceRecoveryAsync_RestartsWhenFailureThresholdIsReached()
    {
        var provider = new TestResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var resource = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            provider,
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Not alive")],
            resourceEvents: resourceEvents);

        await controlPlane.SetResourceRecoveryPolicyAsync(
            "target",
            new ResourceRecoveryPolicy(
                Enabled: true,
                FailureThreshold: 1,
                InitialBackoffSeconds: 10,
                MaxBackoffSeconds: 10));

        var status = await controlPlane.RefreshResourceRecoveryAsync("target");

        Assert.NotNull(status);
        Assert.Equal(ResourceRecoveryState.Restarting, status.State);
        Assert.Equal(1, status.ConsecutiveFailures);
        Assert.Equal(1, status.AttemptCount);
        Assert.NotNull(status.LastAttemptAt);
        Assert.NotNull(status.NextAttemptAt);
        Assert.Equal(["target:restart"], provider.ExecutedActions);

        var events = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target"));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Recovery.RestartAttempted &&
            resourceEvent.Message.Contains("Liveness check 'alive' failed: Not alive", StringComparison.Ordinal));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Recovery.RestartSucceeded &&
            resourceEvent.Severity == ResourceSignalSeverity.Success);
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.Restarted &&
            resourceEvent.Message.Contains("Cause: Liveness check 'alive' failed: Not alive", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RefreshResourceRecoveryAsync_RecordsFailedRestartAttempt()
    {
        var provider = new TestResourceProvider
        {
            FailedActionResourceId = "target",
            FailureMessage = "Container runtime is unavailable."
        };
        var resourceEvents = new InMemoryResourceEventStore();
        var resource = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            provider,
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Not alive")],
            resourceEvents: resourceEvents);

        await controlPlane.SetResourceRecoveryPolicyAsync(
            "target",
            new ResourceRecoveryPolicy(Enabled: true, FailureThreshold: 1));

        var status = await controlPlane.RefreshResourceRecoveryAsync("target");

        Assert.NotNull(status);
        Assert.Equal(ResourceRecoveryState.Unavailable, status.State);
        Assert.Equal("Container runtime is unavailable.", status.LastDetail);
        Assert.Equal(["target:restart"], provider.ExecutedActions);

        var events = resourceEvents.GetEvents(new ResourceEventQuery(ResourceId: "target"));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Recovery.RestartAttempted);
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Recovery.RestartFailed &&
            resourceEvent.Severity == ResourceSignalSeverity.Error &&
            resourceEvent.Message.Contains("Container runtime is unavailable.", StringComparison.Ordinal));
        Assert.Contains(events, resourceEvent =>
            resourceEvent.EventType == ResourceEventTypes.Events.Lifecycle.RestartFailed &&
            resourceEvent.Message.Contains("Cause: Liveness check 'alive' failed: Not alive", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RefreshResourceRecoveryAsync_DoesNotRestartUnknownLiveness()
    {
        var provider = new TestResourceProvider();
        var resource = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            provider,
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unknown, "No signal")]);

        await controlPlane.SetResourceRecoveryPolicyAsync(
            "target",
            new ResourceRecoveryPolicy(Enabled: true, FailureThreshold: 1));

        var status = await controlPlane.RefreshResourceRecoveryAsync("target");

        Assert.NotNull(status);
        Assert.Equal(ResourceRecoveryState.Unavailable, status.State);
        Assert.Equal("No signal", status.LastDetail);
        Assert.Empty(provider.ExecutedActions);
    }

    [Fact]
    public async Task RefreshResourceRecoveryAsync_DoesNotCheckLivenessOrRestartStoppedResource()
    {
        var provider = new TestResourceProvider();
        var evaluator = new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Not alive");
        var resource = CreateResource("target", ResourceState.Stopped) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var controlPlane = CreateControlPlane(
            [resource],
            provider,
            probeEvaluators: [evaluator]);

        await controlPlane.SetResourceRecoveryPolicyAsync(
            "target",
            new ResourceRecoveryPolicy(Enabled: true, FailureThreshold: 1));

        var status = await controlPlane.RefreshResourceRecoveryAsync("target");

        Assert.NotNull(status);
        Assert.Equal(ResourceRecoveryState.WaitingForSignal, status.State);
        Assert.Equal(0, status.ConsecutiveFailures);
        Assert.Equal(0, status.AttemptCount);
        Assert.Contains("waiting for resource state", status.LastDetail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, evaluator.CallCount);
        Assert.Empty(provider.ExecutedActions);
    }

    [Fact]
    public async Task RefreshResourceRecoveryAsync_StartsStoppedResourceAfterPriorHealthySignal()
    {
        var recoveryStore = new InMemoryResourceRecoveryStore();
        var running = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var runningControlPlane = CreateControlPlane(
            [running],
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Healthy, "Alive")],
            resourceRecoveryStore: recoveryStore);
        await runningControlPlane.SetResourceRecoveryPolicyAsync(
            "target",
            new ResourceRecoveryPolicy(Enabled: true, FailureThreshold: 1));

        var healthyStatus = await runningControlPlane.RefreshResourceRecoveryAsync("target");

        Assert.NotNull(healthyStatus);
        Assert.Equal(ResourceRecoveryState.Healthy, healthyStatus.State);

        var provider = new TestResourceProvider();
        var stopped = CreateResource(
            "target",
            ResourceState.Stopped,
            actions: [ResourceAction.Start]) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var stoppedControlPlane = CreateControlPlane(
            [stopped],
            provider,
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Should not be checked")],
            resourceRecoveryStore: recoveryStore);

        var recoveredStatus = await stoppedControlPlane.RefreshResourceRecoveryAsync("target");

        Assert.NotNull(recoveredStatus);
        Assert.Equal(ResourceRecoveryState.Restarting, recoveredStatus.State);
        Assert.Equal(1, recoveredStatus.ConsecutiveFailures);
        Assert.Equal(1, recoveredStatus.AttemptCount);
        Assert.Equal(["target:start"], provider.ExecutedActions);
        Assert.Contains("Executed start", recoveredStatus.LastDetail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshResourceRecoveryAsync_DoesNotStartStoppedResourceAfterCloudShellStop()
    {
        var recoveryStore = new InMemoryResourceRecoveryStore();
        var runningProvider = new TestResourceProvider();
        var running = CreateResource("target", ResourceState.Running) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var runningControlPlane = CreateControlPlane(
            [running],
            runningProvider,
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Healthy, "Alive")],
            resourceRecoveryStore: recoveryStore);
        await runningControlPlane.SetResourceRecoveryPolicyAsync(
            "target",
            new ResourceRecoveryPolicy(Enabled: true, FailureThreshold: 1));
        await runningControlPlane.RefreshResourceRecoveryAsync("target");

        await runningControlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand("target", ResourceActionIds.Stop));

        var stoppedProvider = new TestResourceProvider();
        var stopped = CreateResource(
            "target",
            ResourceState.Stopped,
            actions: [ResourceAction.Start]) with
        {
            HealthChecks = [CreateLivenessCheck()]
        };
        var stoppedControlPlane = CreateControlPlane(
            [stopped],
            stoppedProvider,
            probeEvaluators: [new StaticProbeEvaluator(ResourceHealthStatus.Unhealthy, "Should not be checked")],
            resourceRecoveryStore: recoveryStore);

        var status = await stoppedControlPlane.RefreshResourceRecoveryAsync("target");

        Assert.NotNull(status);
        Assert.Equal(ResourceRecoveryState.WaitingForSignal, status.State);
        Assert.Equal(0, status.ConsecutiveFailures);
        Assert.Equal(0, status.AttemptCount);
        Assert.Equal(["target:stop"], runningProvider.ExecutedActions);
        Assert.Empty(stoppedProvider.ExecutedActions);
    }

    [Fact]
    public async Task DeleteResourceAsync_RejectsUnknownResource()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.DeleteResourceAsync("missing"));

        Assert.Equal(ControlPlaneErrorCodes.ResourceNotRegistered, exception.Error.Code);
        Assert.Equal("Resource 'missing' is not registered.", exception.Message);
    }

    [Fact]
    public async Task DeleteResourceAsync_RejectsDeniedManagePermission()
    {
        var provider = new TestResourceProvider();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            authorization: new DenyAuthorizationService());

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.DeleteResourceAsync("target"));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Equal("The 'resources.manage' permission is required for resource 'target'.", exception.Message);
    }

    [Fact]
    public async Task DeleteResourceAsync_RejectsUnsupportedProviderDelete()
    {
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            new TestReadOnlyResourceProvider());

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.DeleteResourceAsync("target"));

        Assert.Equal(ControlPlaneErrorCodes.ResourceDeleteUnsupported, exception.Error.Code);
        Assert.Equal("Resource 'target' does not support delete.", exception.Message);
    }

    [Fact]
    public async Task DeleteResourceAsync_ReturnsProviderResult()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var result = await controlPlane.DeleteResourceAsync("target");

        Assert.Equal("Deleted target.", result.Message);
    }

    [Fact]
    public async Task DeleteResourceAsync_DeletesDeploymentArtifactsAfterProviderDelete()
    {
        var deploymentArtifacts = new RecordingDeploymentArtifactStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            deploymentArtifactStore: deploymentArtifacts);

        var result = await controlPlane.DeleteResourceAsync("target");

        Assert.Equal("Deleted target.", result.Message);
        Assert.Equal(["target"], deploymentArtifacts.DeletedResourceIds);
    }

    [Fact]
    public async Task GetDeploymentArtifactStoreStatusAsync_ReturnsDisabledWhenFeatureIsDisabled()
    {
        var deploymentArtifacts = new RecordingDeploymentArtifactStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            deploymentArtifactStore: deploymentArtifacts,
            deploymentArtifactOptions: new DeploymentArtifactOptions
            {
                Enabled = false
            });

        var status = await controlPlane.GetDeploymentArtifactStoreStatusAsync("target");

        Assert.False(status.IsEnabled);
        Assert.Equal(DeploymentArtifactStoreKinds.Disabled, status.Kind);
        Assert.Equal(0, status.MaxUploadBytes);
        Assert.Empty(status.AllowedPackageKinds);
    }

    [Fact]
    public async Task CreateDeploymentArtifactUploadSessionAsync_RejectsWhenFeatureIsDisabled()
    {
        var deploymentArtifacts = new RecordingDeploymentArtifactStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            deploymentArtifactStore: deploymentArtifacts,
            deploymentArtifactOptions: new DeploymentArtifactOptions
            {
                Enabled = false
            });

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.CreateDeploymentArtifactUploadSessionAsync(
                new CreateDeploymentArtifactUploadSessionCommand(
                    "application.dotnet-app",
                    "target",
                    "zip",
                    ResourceId: "target")));

        Assert.Equal(ControlPlaneErrorCodes.FeatureDisabled, exception.Error.Code);
        Assert.Contains("Deployment artifact operations are disabled", exception.Message);
    }

    [Fact]
    public async Task ListDeploymentArtifactLayoutsAsync_RejectsWhenFeatureIsDisabled()
    {
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            deploymentArtifactOptions: new DeploymentArtifactOptions
            {
                Enabled = false
            });

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.ListDeploymentArtifactLayoutsAsync(
                "target",
                new DeploymentArtifactLayoutQuery("application.dotnet-app")));

        Assert.Equal(ControlPlaneErrorCodes.FeatureDisabled, exception.Error.Code);
    }

    [Fact]
    public async Task UpdateResourceImageAsync_RejectsUnknownResource()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.UpdateResourceImageAsync(new UpdateResourceImageCommand("missing", "example/api:1")));

        Assert.Equal(ControlPlaneErrorCodes.ResourceNotRegistered, exception.Error.Code);
    }

    [Fact]
    public async Task UpdateResourceImageAsync_RejectsUnsupportedProvider()
    {
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            new TestReadOnlyResourceProvider());

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.UpdateResourceImageAsync(new UpdateResourceImageCommand("target", "example/api:1")));

        Assert.Equal(ControlPlaneErrorCodes.ResourceImageUpdateUnsupported, exception.Error.Code);
        Assert.Equal("Resource 'target' does not support image updates.", exception.Message);
    }

    [Fact]
    public async Task UpdateResourceImageAsync_RejectsDeniedManagePermission()
    {
        var provider = new TestImageUpdateResourceProvider();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            authorization: new DenyAuthorizationService());

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.UpdateResourceImageAsync(new UpdateResourceImageCommand("target", "example/api:1")));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Empty(provider.UpdatedImages);
    }

    [Fact]
    public async Task UpdateResourceImageAsync_ReturnsUnavailableWhenProviderPreflightFails()
    {
        var provider = new TestImageUpdateResourceProvider
        {
            FailureMessage = "Container app resource 'target' cannot update image and restart because restart is blocked."
        };
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.UpdateResourceImageAsync(new UpdateResourceImageCommand("target", "example/api:1")));

        Assert.Equal(ControlPlaneErrorCodes.ResourceImageUpdateUnavailable, exception.Error.Code);
        Assert.Equal(
            "Container app resource 'target' cannot update image and restart because restart is blocked.",
            exception.Message);
        Assert.Empty(provider.UpdatedImages);
    }

    [Fact]
    public async Task UpdateResourceImageAsync_DispatchesToImageUpdateProvider()
    {
        var provider = new TestImageUpdateResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents);

        using var activity = new Activity("update-image-test");
        activity.Start();

        var result = await controlPlane.UpdateResourceImageAsync(
            new UpdateResourceImageCommand(
                "target",
                "example/api:20260608",
                RestartIfRunning: false,
                TriggeredBy: "build-server",
                RequestedReplicas: 2));

        Assert.Equal("Updated target.", result.Message);
        Assert.Equal(["target:example/api:20260608:False:build-server:2"], provider.UpdatedImages);
        var resourceEvent = Assert.Single(resourceEvents.GetEvents(new ResourceEventQuery(
            ResourceId: "target",
            EventType: ResourceEventTypes.Events.Deployment.ImageUpdated,
            TriggeredBy: "build-server",
            TraceId: activity.TraceId.ToString())));
        Assert.Contains("example/api:20260608", resourceEvent.Message, StringComparison.Ordinal);
        Assert.Equal(activity.TraceId.ToString(), resourceEvent.TraceId);
        Assert.Equal(activity.SpanId.ToString(), resourceEvent.SpanId);
    }

    [Fact]
    public async Task UpdateResourceImageAsync_ProjectsImageUpdateProgressToNotification()
    {
        var provider = new TestImageUpdateResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var notifications = new InMemoryCloudShellNotificationStore();
        var sink = new ObservingResourceEventSink(
            resourceEvents,
            [new ResourceEventNotificationProjector(notifications, [new DefaultResourceEventNotificationRule()])]);
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            resourceEventSink: sink,
            notifications: notifications);

        await controlPlane.UpdateResourceImageAsync(
            new UpdateResourceImageCommand(
                "target",
                "example/api:20260608",
                TriggeredBy: "build-server",
                RequestedReplicas: 2));

        Assert.Equal(
            [
                ResourceEventTypes.Events.Deployment.ImageUpdating,
                ResourceEventTypes.Events.Deployment.ImageUpdated
            ],
            resourceEvents
                .GetEvents(new ResourceEventQuery(ResourceId: "target"))
                .Where(resourceEvent => resourceEvent.EventType.StartsWith("event.deployment.image.", StringComparison.Ordinal))
                .OrderBy(resourceEvent => resourceEvent.Timestamp)
                .Select(resourceEvent => resourceEvent.EventType)
                .ToArray());

        var notification = Assert.Single(await controlPlane.ListNotificationsAsync(
            new CloudShellNotificationQuery(RecipientKey: "build-server")));
        Assert.Equal("Update resource image", notification.Title);
        Assert.Equal(CloudShellNotificationStatus.Succeeded, notification.Status);
        Assert.Equal(ResourceEventTypes.Events.Deployment.ImageUpdated, notification.EventType);
        Assert.Equal("resource-update|target|image|build-server", notification.CorrelationId);
        Assert.Equal(CloudShellNotificationTemplateKeys.ResourceUpdateOperation, notification.TemplateKey);
        Assert.Equal(
            CloudShellNotificationOperationKinds.Update,
            notification.Attributes![CloudShellNotificationAttributeNames.OperationKind]);
        Assert.Equal("image", notification.Attributes![CloudShellNotificationAttributeNames.UpdateKind]);
    }

    [Fact]
    public async Task UpdateResourceImageAsync_UpdatesImageNotificationWhenProviderFails()
    {
        var provider = new TestImageUpdateResourceProvider
        {
            FailureMessage = "Image update failed."
        };
        var resourceEvents = new InMemoryResourceEventStore();
        var notifications = new InMemoryCloudShellNotificationStore();
        var sink = new ObservingResourceEventSink(
            resourceEvents,
            [new ResourceEventNotificationProjector(notifications, [new DefaultResourceEventNotificationRule()])]);
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            resourceEventSink: sink,
            notifications: notifications);

        await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.UpdateResourceImageAsync(
                new UpdateResourceImageCommand(
                    "target",
                    "example/api:20260608",
                    TriggeredBy: "build-server")));

        var notification = Assert.Single(await controlPlane.ListNotificationsAsync(
            new CloudShellNotificationQuery(RecipientKey: "build-server")));
        Assert.Equal("Update resource image", notification.Title);
        Assert.Equal(CloudShellNotificationStatus.Failed, notification.Status);
        Assert.Equal(ResourceEventTypes.Events.Deployment.ImageUpdateFailed, notification.EventType);
        Assert.Contains("failed", notification.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UpdateResourceImageAsync_AppliesDescribedDeploymentWhenRuntimeReconciliationRequired()
    {
        var provider = new TestDeploymentImageUpdateResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var deploymentStore = new InMemoryResourceOrchestratorDeploymentStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            deploymentStore: deploymentStore);

        var result = await controlPlane.UpdateResourceImageAsync(
            new UpdateResourceImageCommand(
                "target",
                "example/api:20260623",
                RestartIfRunning: false,
                TriggeredBy: "build-server",
                RequestedReplicas: 2));

        Assert.False(result.RestartRequired);
        Assert.False(result.RuntimeReconciliationRequired);
        Assert.Contains("Updated target.", result.Message, StringComparison.Ordinal);
        Assert.Contains("Applied deployment 'target-deployment'", result.Message, StringComparison.Ordinal);
        Assert.Contains("Tore down replica group 'target-service-revision-1-replicas'", result.Message, StringComparison.Ordinal);
        Assert.Equal(["target:example/api:20260623:False:build-server:2"], provider.UpdatedImages);
        Assert.Equal(["target"], provider.DescribedDeployments);
        var appliedDeployment = Assert.Single(provider.AppliedDeployments);
        Assert.StartsWith(
            "target-deployment:revision-2:env-",
            appliedDeployment,
            StringComparison.Ordinal);
        Assert.Equal(["target-deployment:revision-2"], provider.DescribedTearDowns);
        Assert.Equal(["start:target-service"], provider.PreparedActions);
        Assert.Equal(
            [
                "start:target-service-revision-2-replica-1:1/2",
                "start:target-service-revision-2-replica-2:2/2",
                "stop:target-service-revision-1:1/1"
            ],
            provider.InstanceActions);
        var deploymentRecord = Assert.Single(deploymentStore.List(new ResourceOrchestratorDeploymentQuery(
            SourceResourceId: "target",
            DeploymentId: "target-deployment")));
        Assert.NotNull(deploymentRecord.Revision);
        var deploymentReadModel = Assert.Single(await controlPlane.ListResourceDeploymentsAsync(
            new ResourceDeploymentQuery(
                SourceResourceId: "target",
                DeploymentId: "target-deployment")));
        Assert.Equal("target-deployment", deploymentReadModel.DeploymentId);
        Assert.Equal("default", deploymentReadModel.OrchestratorId);
        Assert.Equal("target", deploymentReadModel.SourceResourceId);
        Assert.Equal("target-service", deploymentReadModel.ServiceId);
        Assert.Equal("revision-2", deploymentReadModel.RuntimeRevisionId);
        Assert.Equal(ResourceOrchestratorDeploymentStatus.Active, deploymentReadModel.Status);
        Assert.Equal("build-server", deploymentReadModel.TriggeredBy);
        Assert.Equal("build-server", deploymentReadModel.ProvisionedBy);
        Assert.NotNull(deploymentReadModel.EnvironmentRevisionId);
        Assert.StartsWith("env-", deploymentReadModel.EnvironmentRevisionId, StringComparison.Ordinal);
        Assert.Equal(1, deploymentReadModel.EnvironmentRevisionNumber);
        Assert.Equal(ResourceOrchestratorRevisionStatus.Active, deploymentReadModel.EnvironmentRevisionStatus);
        Assert.NotNull(deploymentReadModel.ReplicaGroup);
        Assert.NotNull(deploymentReadModel.Definition);
        var revision = deploymentRecord.Revision;
        Assert.NotEqual("revision-2", revision.Id.ToString());
        Assert.StartsWith("env-", revision.Id.ToString(), StringComparison.Ordinal);
        Assert.NotNull(revision.ReplicaGroup);
        var replicaGroup = revision.ReplicaGroup;
        Assert.Equal("target-service-revision-2-replicas", replicaGroup.Id);
        Assert.Equal(
            [
                "target-service-revision-2-replica-1",
                "target-service-revision-2-replica-2"
            ],
            replicaGroup.Instances.Select(instance => instance.Name).ToArray());
        Assert.Contains(
            resourceEvents.GetEvents(new ResourceEventQuery(
                ResourceId: "target",
                EventType: ResourceEventTypes.Events.Deployment.Applied,
                TriggeredBy: "build-server")),
            resourceEvent => resourceEvent.Message.Contains("target-deployment", StringComparison.Ordinal));
        Assert.Contains(
            resourceEvents.GetEvents(new ResourceEventQuery(
                ResourceId: "target",
                EventType: ResourceEventTypes.Events.Deployment.CleanupCompleted,
                TriggeredBy: "build-server")),
            resourceEvent => resourceEvent.Message.Contains(
                "target-service-revision-1-replicas",
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task ExecuteResourceActionAsync_StartAppliesDeploymentForDeploymentCapableResource()
    {
        var provider = new TestDeploymentImageUpdateResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var deploymentStore = new InMemoryResourceOrchestratorDeploymentStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Stopped)],
            provider,
            resourceEvents: resourceEvents,
            deploymentStore: deploymentStore);

        var result = await controlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                "target",
                ResourceActionIds.Start,
                TriggeredBy: "operator"));

        Assert.Contains("Started target.", result.Message, StringComparison.Ordinal);
        Assert.Contains("Applied deployment 'target-deployment'", result.Message, StringComparison.Ordinal);
        Assert.Empty(provider.ExecutedActions);
        Assert.Equal(["target"], provider.DescribedDeployments);
        Assert.Equal(["target-deployment:revision-2"], provider.DescribedTearDowns);
        Assert.Single(provider.AppliedDeployments);
        Assert.Equal(["start:target-service"], provider.PreparedActions);
        Assert.Equal(
            [
                "start:target-service-revision-2-replica-1:1/2",
                "start:target-service-revision-2-replica-2:2/2",
                "stop:target-service-revision-1:1/1"
            ],
            provider.InstanceActions);

        var deploymentRecord = Assert.Single(deploymentStore.List(new ResourceOrchestratorDeploymentQuery(
            SourceResourceId: "target",
            DeploymentId: "target-deployment")));
        Assert.Equal(ResourceOrchestratorDeploymentStatus.Active, deploymentRecord.Status);
        Assert.NotNull(deploymentRecord.Revision);
        Assert.Equal("operator", deploymentRecord.TriggeredBy);
        Assert.Equal("operator", deploymentRecord.Revision?.ProvisionedBy);
        Assert.Equal(2, deploymentRecord.ReplicaGroup?.RequestedReplicas);
        Assert.Contains(
            resourceEvents.GetEvents(new ResourceEventQuery(
                ResourceId: "target",
                EventType: ResourceEventTypes.Events.Deployment.Applied,
                TriggeredBy: "operator")),
            resourceEvent => resourceEvent.Message.Contains("target-deployment", StringComparison.Ordinal));
        Assert.Contains(
            resourceEvents.GetEvents(new ResourceEventQuery(
                ResourceId: "target",
                EventType: ResourceEventTypes.Events.Deployment.CleanupCompleted,
                TriggeredBy: "operator")),
            resourceEvent => resourceEvent.Message.Contains(
                "target-service-revision-1-replicas",
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task UpdateResourceImageAsync_LeavesDeploymentAppliedWhenPostApplyTearDownFails()
    {
        var provider = new TestDeploymentImageUpdateResourceProvider
        {
            FailDeploymentInstanceStop = true
        };
        var resourceEvents = new InMemoryResourceEventStore();
        var deploymentStore = new InMemoryResourceOrchestratorDeploymentStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            deploymentStore: deploymentStore);

        var result = await controlPlane.UpdateResourceImageAsync(
            new UpdateResourceImageCommand(
                "target",
                "example/api:20260623",
                RestartIfRunning: false,
                TriggeredBy: "build-server",
                RequestedReplicas: 2));

        Assert.False(result.RestartRequired);
        Assert.False(result.RuntimeReconciliationRequired);
        Assert.Contains("Updated target.", result.Message, StringComparison.Ordinal);
        Assert.Contains("Applied deployment 'target-deployment'", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Tore down replica group", result.Message, StringComparison.Ordinal);
        var signal = Assert.Single(result.Signals);
        Assert.Equal(ResourceSignalSeverity.Warning, signal.Severity);
        Assert.Contains("Post-apply cleanup", signal.Message, StringComparison.Ordinal);
        Assert.Equal(["target-deployment:revision-2"], provider.DescribedTearDowns);
        Assert.Equal(
            [
                "start:target-service-revision-2-replica-1:1/2",
                "start:target-service-revision-2-replica-2:2/2"
            ],
            provider.InstanceActions);
        var deploymentRecord = Assert.Single(deploymentStore.List(new ResourceOrchestratorDeploymentQuery(
            SourceResourceId: "target",
            DeploymentId: "target-deployment")));
        Assert.Equal(ResourceOrchestratorDeploymentStatus.Active, deploymentRecord.Status);
        Assert.NotNull(deploymentRecord.Revision);
        Assert.Contains(
            resourceEvents.GetEvents(new ResourceEventQuery(
                ResourceId: "target",
                EventType: ResourceEventTypes.Events.Deployment.CleanupRunning,
                TriggeredBy: "build-server")),
            resourceEvent => resourceEvent.Message.Contains(
                "target-service-revision-1-replicas",
                StringComparison.Ordinal));
        var cleanupWarning = Assert.Single(resourceEvents.GetEvents(new ResourceEventQuery(
            ResourceId: "target",
            EventType: ResourceEventTypes.Events.Deployment.CleanupWarning,
            TriggeredBy: "build-server")));
        Assert.Equal(ResourceSignalSeverity.Warning, cleanupWarning.Severity);
        Assert.Contains("Deployment instance stop failed.", cleanupWarning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateResourceImageAsync_NotifiesProviderWhenDeploymentApplyFails()
    {
        var provider = new TestDeploymentImageUpdateResourceProvider
        {
            FailDeploymentInstanceStart = true
        };
        var deploymentStore = new InMemoryResourceOrchestratorDeploymentStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            deploymentStore: deploymentStore);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controlPlane.UpdateResourceImageAsync(
                new UpdateResourceImageCommand(
                    "target",
                    "example/api:20260623",
                    RestartIfRunning: false,
                    TriggeredBy: "build-server",
                    RequestedReplicas: 2)));

        Assert.Equal("Deployment instance start failed.", exception.Message);
        Assert.Equal(["target-deployment:revision-2:Deployment instance start failed."], provider.FailedDeployments);
        var deploymentRecord = Assert.Single(deploymentStore.List(new ResourceOrchestratorDeploymentQuery(
            SourceResourceId: "target",
            DeploymentId: "target-deployment")));
        Assert.Equal(ResourceOrchestratorDeploymentStatus.Failed, deploymentRecord.Status);
        Assert.Null(deploymentRecord.Revision);
    }

    [Fact]
    public async Task UpdateResourceReplicasAsync_RejectsInvalidReplicaCount()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.UpdateResourceReplicasAsync(new UpdateResourceReplicasCommand("target", 0)));

        Assert.Equal(ControlPlaneErrorCodes.InvalidRequest, exception.Error.Code);
        Assert.Equal("Replicas must be greater than or equal to 1.", exception.Message);
    }

    [Fact]
    public async Task UpdateResourceReplicasAsync_RejectsUnknownResource()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.UpdateResourceReplicasAsync(new UpdateResourceReplicasCommand("missing", 2)));

        Assert.Equal(ControlPlaneErrorCodes.ResourceNotRegistered, exception.Error.Code);
    }

    [Fact]
    public async Task UpdateResourceReplicasAsync_RejectsUnsupportedProvider()
    {
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            new TestReadOnlyResourceProvider());

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.UpdateResourceReplicasAsync(new UpdateResourceReplicasCommand("target", 2)));

        Assert.Equal(ControlPlaneErrorCodes.ResourceReplicasUpdateUnsupported, exception.Error.Code);
        Assert.Equal("Resource 'target' does not support replica updates.", exception.Message);
    }

    [Fact]
    public async Task UpdateResourceReplicasAsync_RejectsDeniedManagePermission()
    {
        var provider = new TestReplicaUpdateResourceProvider();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            authorization: new DenyAuthorizationService());

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.UpdateResourceReplicasAsync(new UpdateResourceReplicasCommand("target", 2)));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Empty(provider.UpdatedReplicas);
    }

    [Fact]
    public async Task UpdateResourceReplicasAsync_ReturnsUnavailableWhenProviderPreflightFails()
    {
        var provider = new TestReplicaUpdateResourceProvider
        {
            FailureMessage = "Container app resource 'target' cannot update replicas and restart because restart is blocked."
        };
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.UpdateResourceReplicasAsync(new UpdateResourceReplicasCommand("target", 3)));

        Assert.Equal(ControlPlaneErrorCodes.ResourceReplicasUpdateUnavailable, exception.Error.Code);
        Assert.Equal(
            "Container app resource 'target' cannot update replicas and restart because restart is blocked.",
            exception.Message);
        Assert.Empty(provider.UpdatedReplicas);
    }

    [Fact]
    public async Task UpdateResourceReplicasAsync_DispatchesToReplicaUpdateProvider()
    {
        var provider = new TestReplicaUpdateResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents);

        var result = await controlPlane.UpdateResourceReplicasAsync(
            new UpdateResourceReplicasCommand(
                "target",
                3,
                RestartIfRunning: false,
                TriggeredBy: "load-balancer"));

        Assert.Equal("Updated target.", result.Message);
        Assert.Equal(["target:3:False:load-balancer"], provider.UpdatedReplicas);
        var resourceEvent = Assert.Single(resourceEvents.GetEvents(new ResourceEventQuery(
            ResourceId: "target",
            EventType: ResourceEventTypes.Events.Deployment.ReplicasUpdated,
            TriggeredBy: "load-balancer")));
        Assert.Contains("3", resourceEvent.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateResourceReplicasAsync_ProjectsReplicaUpdateProgressToNotification()
    {
        var provider = new TestReplicaUpdateResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var notifications = new InMemoryCloudShellNotificationStore();
        var sink = new ObservingResourceEventSink(
            resourceEvents,
            [new ResourceEventNotificationProjector(notifications, [new DefaultResourceEventNotificationRule()])]);
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            resourceEventSink: sink,
            notifications: notifications);

        await controlPlane.UpdateResourceReplicasAsync(
            new UpdateResourceReplicasCommand(
                "target",
                3,
                TriggeredBy: "operator"));

        Assert.Equal(
            [
                ResourceEventTypes.Events.Deployment.ReplicasUpdating,
                ResourceEventTypes.Events.Deployment.ReplicasUpdated
            ],
            resourceEvents
                .GetEvents(new ResourceEventQuery(ResourceId: "target"))
                .Where(resourceEvent => resourceEvent.EventType.StartsWith("event.deployment.replicas.", StringComparison.Ordinal))
                .OrderBy(resourceEvent => resourceEvent.Timestamp)
                .Select(resourceEvent => resourceEvent.EventType)
                .ToArray());

        var notification = Assert.Single(await controlPlane.ListNotificationsAsync(
            new CloudShellNotificationQuery(RecipientKey: "operator")));
        Assert.Equal("Update resource replicas", notification.Title);
        Assert.Equal(CloudShellNotificationStatus.Succeeded, notification.Status);
        Assert.Equal(ResourceEventTypes.Events.Deployment.ReplicasUpdated, notification.EventType);
        Assert.Equal("resource-update|target|replicas|operator", notification.CorrelationId);
        Assert.Equal(CloudShellNotificationTemplateKeys.ResourceUpdateOperation, notification.TemplateKey);
        Assert.Equal(
            CloudShellNotificationOperationKinds.Update,
            notification.Attributes![CloudShellNotificationAttributeNames.OperationKind]);
        Assert.Equal("replicas", notification.Attributes![CloudShellNotificationAttributeNames.UpdateKind]);
    }

    [Fact]
    public async Task UpdateResourceReplicasAsync_AppliesScaleDeploymentWhenRuntimeReconciliationRequired()
    {
        var provider = new TestDeploymentImageUpdateResourceProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var deploymentStore = new InMemoryResourceOrchestratorDeploymentStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            provider,
            resourceEvents: resourceEvents,
            deploymentStore: deploymentStore);
        await controlPlane.UpdateResourceImageAsync(
            new UpdateResourceImageCommand(
                "target",
                "example/api:20260623",
                RestartIfRunning: false,
                TriggeredBy: "build-server",
                RequestedReplicas: 2));

        var result = await controlPlane.UpdateResourceReplicasAsync(
            new UpdateResourceReplicasCommand(
                "target",
                4,
                RestartIfRunning: false,
                TriggeredBy: "operator"));

        Assert.False(result.RestartRequired);
        Assert.False(result.RuntimeReconciliationRequired);
        Assert.Contains("Updated target.", result.Message, StringComparison.Ordinal);
        Assert.Contains("Applied deployment 'target-deployment'", result.Message, StringComparison.Ordinal);
        Assert.Equal(["target:4:False:operator"], provider.UpdatedReplicas);
        Assert.Equal(
            [
                "start:target-service",
                "start:target-service"
            ],
            provider.PreparedActions);
        Assert.Equal(
            [
                "start:target-service-revision-2-replica-1:1/2",
                "start:target-service-revision-2-replica-2:2/2",
                "stop:target-service-revision-1:1/1",
                "start:target-service-revision-2-replica-3:3/4",
                "start:target-service-revision-2-replica-4:4/4"
            ],
            provider.InstanceActions);
        Assert.Equal(
            [
                "target-deployment:revision-2",
                "target-deployment:revision-2"
            ],
            provider.DescribedTearDowns);
        var deploymentRecords = deploymentStore.List(new ResourceOrchestratorDeploymentQuery(
            SourceResourceId: "target",
            DeploymentId: "target-deployment",
            MaxRecords: 10));
        Assert.Equal(2, deploymentRecords.Count);
        Assert.Equal(
            [2, 4],
            deploymentRecords
                .OrderBy(record => record.CompletedAt ?? record.StartedAt)
                .Select(record => record.ReplicaGroup?.RequestedReplicas ?? 0)
                .ToArray());
        var scaleRecord = deploymentRecords
            .OrderBy(record => record.CompletedAt ?? record.StartedAt)
            .Last();
        Assert.Equal(ResourceOrchestratorDeploymentStatus.Active, scaleRecord.Status);
        Assert.Equal("operator", scaleRecord.TriggeredBy);
        Assert.Equal("Replica scaling requested runtime reconciliation.", scaleRecord.Cause);
        Assert.Equal(4, scaleRecord.ReplicaGroup?.RequestedReplicas);
        Assert.Equal(2, scaleRecord.Revision?.RevisionNumber);
        Assert.Contains(
            resourceEvents.GetEvents(new ResourceEventQuery(
                ResourceId: "target",
                EventType: ResourceEventTypes.Events.Deployment.Applied,
                TriggeredBy: "operator")),
            resourceEvent => resourceEvent.Message.Contains("target-deployment", StringComparison.Ordinal));
        Assert.Empty(resourceEvents.GetEvents(new ResourceEventQuery(
            ResourceId: "target",
            EventType: ResourceEventTypes.Events.Deployment.CleanupCompleted,
            TriggeredBy: "operator")));
    }


    [Fact]
    public async Task RegisterResourceAsync_RejectsUnknownProvider()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.RegisterResourceAsync(new RegisterResourceCommand("missing", "target")));

        Assert.Equal(ControlPlaneErrorCodes.ResourceProviderNotFound, exception.Error.Code);
        Assert.Equal("Resource provider 'missing' is not registered.", exception.Message);
    }

    [Fact]
    public async Task RegisterResourceAsync_RejectsUnknownResource()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.RegisterResourceAsync(new RegisterResourceCommand("test", "missing")));

        Assert.Equal(ControlPlaneErrorCodes.ResourceNotAvailable, exception.Error.Code);
        Assert.Equal("Resource 'missing' is not available.", exception.Message);
    }

    [Fact]
    public async Task RegisterResourceAsync_RejectsUnknownResourceGroup()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.RegisterResourceAsync(new RegisterResourceCommand("test", "target", "missing-group")));

        Assert.Equal(ControlPlaneErrorCodes.ResourceGroupNotFound, exception.Error.Code);
        Assert.Equal("Resource group 'missing-group' could not be found.", exception.Message);
    }

    [Fact]
    public async Task RegisterResourceAsync_RejectsSelfDependencies()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.RegisterResourceAsync(
                new RegisterResourceCommand("test", "target", DependsOn: [" TARGET "])));

        Assert.Equal(ControlPlaneErrorCodes.ResourceSelfDependency, exception.Error.Code);
        Assert.Equal("Resource 'target' cannot depend on itself.", exception.Message);
    }

    [Fact]
    public async Task RegisterResourceAsync_NormalizesDependencies()
    {
        var controlPlane = CreateControlPlane(
            [
                CreateResource("target", ResourceState.Running),
                CreateResource("dependency", ResourceState.Running)
            ]);

        await controlPlane.RegisterResourceAsync(
            new RegisterResourceCommand("test", "target", DependsOn: [" dependency ", "DEPENDENCY"]));

        var registration = await controlPlane.GetResourceRegistrationAsync("target");
        Assert.NotNull(registration);
        Assert.Equal(["dependency"], registration.DependsOn);
    }

    [Fact]
    public async Task AssignResourceGroupAsync_NormalizesGroupAndDependencies()
    {
        var group = new ResourceGroup("group-one", "Group One", "Test group", []);
        var controlPlane = CreateControlPlane(
            [
                CreateResource("target", ResourceState.Running),
                CreateResource("dependency", ResourceState.Running)
            ],
            groups: [group]);

        await controlPlane.AssignResourceGroupAsync(
            new AssignResourceGroupCommand(" target ", " group-one ", [" dependency ", "DEPENDENCY"]));

        var registration = await controlPlane.GetResourceRegistrationAsync("target");
        Assert.NotNull(registration);
        Assert.Equal("group-one", registration.ResourceGroupId);
        Assert.Equal(["dependency"], registration.DependsOn);
    }

    [Fact]
    public async Task SetResourceDependenciesAsync_RejectsUnknownDependencies()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.SetResourceDependenciesAsync(
                new SetResourceDependenciesCommand("target", ["missing"])));

        Assert.Equal(ControlPlaneErrorCodes.ResourceNotAvailable, exception.Error.Code);
        Assert.Equal("Resource 'missing' is not available.", exception.Message);
    }

    [Fact]
    public async Task SetResourceIdentityAsync_StoresIdentityBinding()
    {
        var controlPlane = CreateControlPlane([CreateResource("target", ResourceState.Running)]);

        await controlPlane.SetResourceIdentityAsync(
            new SetResourceIdentityCommand(
                " target ",
                ResourceIdentityBinding.RequireIdentity()));

        var registration = await controlPlane.GetResourceRegistrationAsync("target");
        Assert.NotNull(registration);
        Assert.NotNull(registration.IdentityBinding);
        Assert.Equal(ResourceIdentityBindingKind.Required, registration.IdentityBinding.Kind);

        await controlPlane.SetResourceIdentityAsync(new SetResourceIdentityCommand("target", null));
        registration = await controlPlane.GetResourceRegistrationAsync("target");
        Assert.NotNull(registration);
        Assert.Null(registration.IdentityBinding);
    }

    [Fact]
    public async Task SetResourceIdentityAsync_RejectsDeniedManagePermission()
    {
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            authorization: new PermissionAuthorizationService(CloudShellPermissions.Resources.Read));

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.SetResourceIdentityAsync(
                new SetResourceIdentityCommand("target", ResourceIdentityBinding.RequireIdentity())));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
    }

    [Fact]
    public async Task CreateResourceAsync_RejectsMissingConfiguration()
    {
        var controlPlane = CreateControlPlane([]);

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.CreateResourceAsync(
                new CreateResourceCommand("test", "test.resource", "target", "Target", default)));

        Assert.Equal(ControlPlaneErrorCodes.InvalidRequest, exception.Error.Code);
        Assert.Equal("Configuration is required.", exception.Message);
    }

    [Fact]
    public async Task CreateResourceAsync_PassesClassAndAttributesToCreationProvider()
    {
        var provider = new TestResourceCreationProvider();
        var controlPlane = CreateControlPlane(
            [],
            provider,
            resourceTypeClasses: new Dictionary<string, ResourceClass>
            {
                ["test.resource"] = ResourceClass.Project
            });

        await controlPlane.CreateResourceAsync(
            new CreateResourceCommand(
                "test",
                "test.resource",
                "target",
                "Target",
                JsonSerializer.SerializeToElement(new { enabled = true }),
                ResourceClass: ResourceClass.Project,
                Attributes: new Dictionary<string, string>
                {
                    [" project.path "] = " src/API/API.csproj ",
                    ["empty"] = ""
                }));

        Assert.NotNull(provider.CreatedRequest);
        Assert.Equal(ResourceClass.Project, provider.CreatedRequest.ResourceClass);
        Assert.Equal("src/API/API.csproj", provider.CreatedRequest.ResourceAttributes["project.path"]);
        Assert.False(provider.CreatedRequest.ResourceAttributes.ContainsKey("empty"));
    }

    [Fact]
    public async Task ApplyResourceTemplateAsync_RejectsLocalPathAttributesWhenHostOptionDisabled()
    {
        var controlPlane = CreateControlPlane(
            [],
            allowLocalPathResourceDefinitions: false);

        var result = await controlPlane.ApplyResourceTemplateAsync(
            CreateDotnetAppTemplate(
                new Dictionary<GraphResourceAttributeId, GraphResourceAttributeValue>
                {
                    [AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath] = "src/API/API.csproj"
                }));

        Assert.False(result.IsCommitted);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(GraphResourceDefinitionDiagnosticCodes.LocalPathResourceDefinitionNotAllowed, diagnostic.Code);
        Assert.Equal(AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath, diagnostic.Target);
    }

    [Fact]
    public async Task ApplyResourceTemplateAsync_AllowsLocalPathAttributesWhenHostOptionEnabled()
    {
        var controlPlane = CreateControlPlane(
            [CreateResource("application.dotnet-app:api", ResourceState.Stopped)],
            allowLocalPathResourceDefinitions: true);

        var result = await controlPlane.ApplyResourceTemplateAsync(
            CreateDotnetAppTemplate(
                new Dictionary<GraphResourceAttributeId, GraphResourceAttributeValue>
                {
                    [AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath] = "src/API/API.csproj"
                }));

        Assert.True(result.IsCommitted, string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
    }

    [Fact]
    public async Task ApplyResourceTemplateAsync_AllowsArtifactModeWhenLocalPathAttributesDisabled()
    {
        var controlPlane = CreateControlPlane(
            [CreateResource("application.dotnet-app:api", ResourceState.Stopped)],
            allowLocalPathResourceDefinitions: false);

        var result = await controlPlane.ApplyResourceTemplateAsync(
            CreateDotnetAppTemplate(
                new Dictionary<GraphResourceAttributeId, GraphResourceAttributeValue>
                {
                    [ApplicationArtifactAttributeIds.Enabled] = true,
                    [ApplicationArtifactAttributeIds.SourceKind] =
                        DeploymentArtifactSourceKinds.UploadedArtifact,
                    [ApplicationArtifactAttributeIds.SourceOwner] =
                        ApplicationArtifactAttributeIds.ResourceManagerUiSourceOwner
                }));

        Assert.True(result.IsCommitted, string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
    }

    [Fact]
    public async Task ApplyResourceTemplateAsync_ProjectsSuccessfulApplyNotification()
    {
        var notifications = new InMemoryCloudShellNotificationStore();
        var changes = new List<CloudShellNotificationChangeKind>();
        notifications.NotificationsChanged += (_, args) => changes.Add(args.Kind);
        var controlPlane = CreateControlPlane(
            [CreateResource("application.dotnet-app:api", ResourceState.Stopped)],
            notifications: notifications,
            allowLocalPathResourceDefinitions: false);

        var result = await controlPlane.ApplyResourceTemplateAsync(
            CreateDotnetAppTemplate(
                new Dictionary<GraphResourceAttributeId, GraphResourceAttributeValue>
                {
                    [ApplicationArtifactAttributeIds.Enabled] = true,
                    [ApplicationArtifactAttributeIds.SourceKind] =
                        DeploymentArtifactSourceKinds.UploadedArtifact,
                    [ApplicationArtifactAttributeIds.SourceOwner] =
                        ApplicationArtifactAttributeIds.ResourceManagerUiSourceOwner
                }));

        Assert.True(result.IsCommitted, string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        var notification = Assert.Single(await controlPlane.ListNotificationsAsync(
            new CloudShellNotificationQuery(RecipientKey: "user")));
        Assert.Equal("Apply resource template", notification.Title);
        Assert.Equal("Resource template 'local' applied.", notification.Message);
        Assert.Equal(ResourceSignalSeverity.Success, notification.Severity);
        Assert.Equal(CloudShellNotificationStatus.Succeeded, notification.Status);
        Assert.Equal("application.dotnet-app:api", notification.ResourceId);
        Assert.Equal(CloudShellNotificationTemplateKeys.ResourceTemplateApplyOperation, notification.TemplateKey);
        Assert.Equal(
            CloudShellNotificationOperationKinds.TemplateApply,
            notification.Attributes![CloudShellNotificationAttributeNames.OperationKind]);
        Assert.Equal("CreateOrUpdate", notification.Attributes![CloudShellNotificationAttributeNames.ApplyMode]);
        Assert.Equal("1", notification.Attributes![CloudShellNotificationAttributeNames.ResourceCount]);
        Assert.Null(notification.Actions);
        Assert.Equal(
            [
                CloudShellNotificationChangeKind.Created,
                CloudShellNotificationChangeKind.Updated
            ],
            changes);
    }

    [Fact]
    public async Task ApplyResourceTemplateAsync_ProjectsApplicationArtifactApplyNotification()
    {
        var notifications = new InMemoryCloudShellNotificationStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("application.dotnet-app:api", ResourceState.Stopped)],
            notifications: notifications,
            allowLocalPathResourceDefinitions: false);

        var result = await controlPlane.ApplyResourceTemplateAsync(
            CreateDotnetAppTemplate(
                new Dictionary<GraphResourceAttributeId, GraphResourceAttributeValue>
                {
                    [ApplicationArtifactAttributeIds.Enabled] = true,
                    [ApplicationArtifactAttributeIds.SourceKind] =
                        DeploymentArtifactSourceKinds.UploadedArtifact,
                    [ApplicationArtifactAttributeIds.SourceOwner] =
                        ApplicationArtifactAttributeIds.ResourceManagerUiSourceOwner,
                    [ApplicationArtifactAttributeIds.Source] =
                        GraphResourceAttributeValue.FromObject(new ApplicationArtifactReference(
                            "artifact-api",
                            "revision-1",
                            "zip",
                            new string('a', 64),
                            1024,
                            ArtifactLayoutKind: "dotnetPublishedOutput"))
                },
                templateName: "application-artifact:application.dotnet-app:api"));

        Assert.True(result.IsCommitted, string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Message)));
        var notification = Assert.Single(await controlPlane.ListNotificationsAsync(
            new CloudShellNotificationQuery(RecipientKey: "user")));
        Assert.Equal("Apply application artifact", notification.Title);
        Assert.Equal(CloudShellNotificationTemplateKeys.ApplicationArtifactApplyOperation, notification.TemplateKey);
        Assert.Equal(
            CloudShellNotificationOperationKinds.ApplicationArtifactApply,
            notification.Attributes![CloudShellNotificationAttributeNames.OperationKind]);
        Assert.Equal(
            "application-artifact:application.dotnet-app:api",
            notification.Attributes[CloudShellNotificationAttributeNames.TemplateName]);
        Assert.Equal("application.dotnet-app:api", notification.ResourceId);
    }

    [Fact]
    public async Task ApplyResourceTemplateAsync_ProjectsRejectedApplyNotification()
    {
        var notifications = new InMemoryCloudShellNotificationStore();
        var controlPlane = CreateControlPlane(
            [],
            notifications: notifications,
            allowLocalPathResourceDefinitions: false);

        var result = await controlPlane.ApplyResourceTemplateAsync(
            CreateDotnetAppTemplate(
                new Dictionary<GraphResourceAttributeId, GraphResourceAttributeValue>
                {
                    [AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath] = "src/API/API.csproj"
                }));

        Assert.False(result.IsCommitted);
        var notification = Assert.Single(await controlPlane.ListNotificationsAsync(
            new CloudShellNotificationQuery(RecipientKey: "user")));
        Assert.Equal("Apply resource template", notification.Title);
        Assert.Equal("Resource template 'local' was not applied.", notification.Message);
        Assert.Equal(ResourceSignalSeverity.Error, notification.Severity);
        Assert.Equal(CloudShellNotificationStatus.Failed, notification.Status);
        Assert.Null(notification.ResourceId);
        Assert.Null(notification.Actions);
        Assert.Equal(
            CloudShellNotificationOperationKinds.TemplateApply,
            notification.Attributes![CloudShellNotificationAttributeNames.OperationKind]);
        Assert.Equal("local", notification.Attributes![CloudShellNotificationAttributeNames.TemplateName]);
    }

    [Fact]
    public async Task ApplyResourceTemplateAsync_AddsActionsForRejectedExistingResourceApply()
    {
        var notifications = new InMemoryCloudShellNotificationStore();
        var controlPlane = CreateControlPlane(
            [CreateResource("application.dotnet-app:api", ResourceState.Stopped)],
            notifications: notifications,
            allowLocalPathResourceDefinitions: false);

        var result = await controlPlane.ApplyResourceTemplateAsync(
            CreateDotnetAppTemplate(
                new Dictionary<GraphResourceAttributeId, GraphResourceAttributeValue>
                {
                    [AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath] = "src/API/API.csproj"
                }));

        Assert.False(result.IsCommitted);
        var notification = Assert.Single(await controlPlane.ListNotificationsAsync(
            new CloudShellNotificationQuery(RecipientKey: "user")));
        Assert.Equal(CloudShellNotificationStatus.Failed, notification.Status);
        Assert.Equal("application.dotnet-app:api", notification.ResourceId);
        Assert.Collection(
            notification.Actions!,
            action =>
            {
                Assert.Equal(CloudShellNotificationActionIds.OpenResource, action.Id);
                Assert.Equal("/resources/application.dotnet-app%3Aapi", action.Target!.Href);
                Assert.True(action.IsPrimary);
            },
            action =>
            {
                Assert.Equal(CloudShellNotificationActionIds.ViewActivity, action.Id);
                Assert.Equal("/resources/application.dotnet-app%3Aapi/activity", action.Target!.Href);
                Assert.False(action.IsPrimary);
            });
    }

    [Fact]
    public async Task CreateResourceAsync_UsesResourceTypeClassWhenCreationClassIsOmitted()
    {
        var provider = new TestResourceCreationProvider();
        var controlPlane = CreateControlPlane(
            [],
            provider,
            resourceTypeClasses: new Dictionary<string, ResourceClass>
            {
                ["test.resource"] = ResourceClass.Project
            });

        await controlPlane.CreateResourceAsync(
            new CreateResourceCommand(
                "test",
                "test.resource",
                "target",
                "Target",
                JsonSerializer.SerializeToElement(new { enabled = true })));

        Assert.NotNull(provider.CreatedRequest);
        Assert.Equal(ResourceClass.Project, provider.CreatedRequest.ResourceClass);
    }

    [Fact]
    public async Task CreateResourceAsync_StartsResourceWhenRequested()
    {
        var provider = new TestResourceCreationProvider();
        var controlPlane = CreateControlPlane([], provider);

        await controlPlane.CreateResourceAsync(
            new CreateResourceCommand(
                "test",
                "test.resource",
                "target",
                "Target",
                JsonSerializer.SerializeToElement(new { enabled = true }),
                StartAfterCreate: true));

        Assert.NotNull(provider.CreatedRequest);
        Assert.Equal(["target:start"], provider.ExecutedActions);
    }

    [Fact]
    public async Task CreateResourceAsync_ProjectsCreateProgressToNotification()
    {
        var provider = new TestResourceCreationProvider();
        var resourceEvents = new InMemoryResourceEventStore();
        var notifications = new InMemoryCloudShellNotificationStore();
        var sink = new ObservingResourceEventSink(
            resourceEvents,
            [new ResourceEventNotificationProjector(notifications, [new DefaultResourceEventNotificationRule()])]);
        var controlPlane = CreateControlPlane(
            [],
            provider,
            resourceEvents: resourceEvents,
            resourceEventSink: sink,
            notifications: notifications,
            httpContextAccessor: CreateHttpContextAccessor(new Claim(ClaimTypes.Name, "operator")));

        await controlPlane.CreateResourceAsync(
            new CreateResourceCommand(
                "test",
                "test.resource",
                "target",
                "Target",
                JsonSerializer.SerializeToElement(new { enabled = true })));

        Assert.Equal(
            [
                ResourceEventTypes.Events.Resource.Creating,
                ResourceEventTypes.Events.Resource.Created
            ],
            resourceEvents
                .GetEvents(new ResourceEventQuery(ResourceId: "target"))
                .OrderBy(resourceEvent => resourceEvent.Timestamp)
                .Select(resourceEvent => resourceEvent.EventType)
                .ToArray());

        var notification = Assert.Single(await controlPlane.ListNotificationsAsync(
            new CloudShellNotificationQuery(RecipientKey: "operator")));
        Assert.Equal("Create resource", notification.Title);
        Assert.Equal("Resource 'Target' created.", notification.Message);
        Assert.Equal(CloudShellNotificationStatus.Succeeded, notification.Status);
        Assert.Equal(ResourceEventTypes.Events.Resource.Created, notification.EventType);
        Assert.Equal("resource-create|target|create|operator", notification.CorrelationId);
        Assert.Equal(CloudShellNotificationTemplateKeys.ResourceCreateOperation, notification.TemplateKey);
        Assert.Equal(
            CloudShellNotificationOperationKinds.Create,
            notification.Attributes![CloudShellNotificationAttributeNames.OperationKind]);
    }

    [Fact]
    public async Task CreateResourceAsync_UpdatesCreateNotificationWhenProviderFails()
    {
        var provider = new TestResourceCreationProvider
        {
            FailCreate = true
        };
        var resourceEvents = new InMemoryResourceEventStore();
        var notifications = new InMemoryCloudShellNotificationStore();
        var sink = new ObservingResourceEventSink(
            resourceEvents,
            [new ResourceEventNotificationProjector(notifications, [new DefaultResourceEventNotificationRule()])]);
        var controlPlane = CreateControlPlane(
            [],
            provider,
            resourceEvents: resourceEvents,
            resourceEventSink: sink,
            notifications: notifications,
            httpContextAccessor: CreateHttpContextAccessor(new Claim(ClaimTypes.Name, "operator")));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            controlPlane.CreateResourceAsync(
                new CreateResourceCommand(
                    "test",
                    "test.resource",
                    "target",
                    "Target",
                    JsonSerializer.SerializeToElement(new { enabled = true }))));

        var notification = Assert.Single(await controlPlane.ListNotificationsAsync(
            new CloudShellNotificationQuery(RecipientKey: "operator")));
        Assert.Equal("Create resource", notification.Title);
        Assert.Equal(CloudShellNotificationStatus.Failed, notification.Status);
        Assert.Equal(ResourceEventTypes.Events.Resource.CreateFailed, notification.EventType);
        Assert.Contains("creation failed", notification.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateResourceAsync_RejectsStorageOwnedVolumeWithoutStorageManagePermission()
    {
        var options = new PlatformResourceOptions();
        var platformStore = new PlatformResourceStore(
            options,
            new TestHostEnvironment(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        var provider = new PlatformResourceProvider(platformStore, options);
        var storage = CreateStorageResource("storage:local");
        var controlPlane = CreateControlPlane(
            [storage],
            provider,
            authorization: new ResourceScopedAuthorizationService(),
            resourceTypeClasses: new Dictionary<string, ResourceClass>
            {
                [PlatformResourceProvider.VolumeResourceType] = ResourceClass.Storage
            });

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.CreateResourceAsync(CreateStorageOwnedVolumeCommand()));

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Equal(
            $"The '{CloudShellPermissions.Resources.Manage}' permission is required for resource 'storage:local'.",
            exception.Message);
    }

    [Fact]
    public async Task CreateResourceAsync_AllowsStorageOwnedVolumeWithStorageManagePermission()
    {
        var options = new PlatformResourceOptions();
        var platformStore = new PlatformResourceStore(
            options,
            new TestHostEnvironment(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        var provider = new PlatformResourceProvider(platformStore, options);
        var storage = CreateStorageResource("storage:local");
        var controlPlane = CreateControlPlane(
            [storage],
            provider,
            authorization: new ResourceScopedAuthorizationService(
                ("storage:local", CloudShellPermissions.Resources.Manage)),
            resourceTypeClasses: new Dictionary<string, ResourceClass>
            {
                [PlatformResourceProvider.VolumeResourceType] = ResourceClass.Storage
            });

        await controlPlane.CreateResourceAsync(CreateStorageOwnedVolumeCommand());

        var volume = Assert.Single(provider.GetResources(), resource => resource.Id == "volume:data");
        Assert.Equal("storage:local", volume.ParentResourceId);
        Assert.Equal(ResourceVisibility.Hidden, volume.Visibility);
    }

    [Fact]
    public async Task CreateResourceAsync_AllowsStorageOwnedVolumeWithUserResourcePermissionClaim()
    {
        var options = new PlatformResourceOptions();
        var platformStore = new PlatformResourceStore(
            options,
            new TestHostEnvironment(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        var provider = new PlatformResourceProvider(platformStore, options);
        var storage = CreateStorageResource("storage:local");
        var controlPlane = CreateControlPlane(
            [storage],
            provider,
            authorization: CreateClaimsAuthorization(
                CreateResourcePermissionClaim(
                    storage.Id,
                    CloudShellPermissions.Resources.Manage)),
            resourceTypeClasses: new Dictionary<string, ResourceClass>
            {
                [PlatformResourceProvider.VolumeResourceType] = ResourceClass.Storage
            });

        await controlPlane.CreateResourceAsync(CreateStorageOwnedVolumeCommand());

        var volume = Assert.Single(provider.GetResources(), resource => resource.Id == "volume:data");
        Assert.Equal("storage:local", volume.ParentResourceId);
        Assert.Equal(ResourceVisibility.Hidden, volume.Visibility);
    }

    [Fact]
    public async Task DefaultOrchestrator_ExecutesReplicaGroupForReplicas()
    {
        var resource = CreateResource("application:api", ResourceState.Stopped);
        var provider = new TestOrchestratorServiceProcedureProvider();
        var resourceManager = new TestResourceManagerStore(
            [resource],
            [provider],
            [],
            new Dictionary<string, ResourceClass>());
        var registrations = new TestResourceRegistrationStore(
            [
                new ResourceRegistration(
                    resource.Id,
                    provider.Id,
                    null,
                    DateTimeOffset.UtcNow,
                    [])
            ]);
        var orchestrator = new DefaultResourceOrchestrator();

        var result = await orchestrator.ExecuteActionAsync(
            new ResourceOrchestrationContext(
                resource,
                registrations.GetRegistration(resource.Id),
                null,
                resourceManager,
                registrations),
            ResourceAction.Start);

        Assert.Equal("Started application:api.", result.Message);
        Assert.Equal(["start:api"], provider.PreparedActions);
        Assert.Equal(
            [
                "start:api-replica-1:1/3",
                "start:api-replica-2:2/3",
                "start:api-replica-3:3/3"
            ],
            provider.InstanceActions);
    }

    [Fact]
    public async Task CreateResourceAsync_RejectsResourceClassMismatch()
    {
        var provider = new TestResourceCreationProvider();
        var controlPlane = CreateControlPlane(
            [],
            provider,
            resourceTypeClasses: new Dictionary<string, ResourceClass>
            {
                ["test.resource"] = ResourceClass.Project
            });

        var exception = await Assert.ThrowsAsync<ControlPlaneException>(() =>
            controlPlane.CreateResourceAsync(
                new CreateResourceCommand(
                    "test",
                    "test.resource",
                    "target",
                    "Target",
                    JsonSerializer.SerializeToElement(new { enabled = true }),
                    ResourceClass: ResourceClass.Container)));

        Assert.Equal(ControlPlaneErrorCodes.ResourceClassMismatch, exception.Error.Code);
        Assert.Contains("requires class 'Project'", exception.Message, StringComparison.Ordinal);
        Assert.Null(provider.CreatedRequest);
    }

    [Fact]
    public async Task ListTraceSpansAsync_RequiresTraceReadPermission()
    {
        var controlPlane = CreateControlPlane(
            [CreateResource("target", ResourceState.Running)],
            authorization: new DenyAuthorizationService());

        var exception = await Assert.ThrowsAsync<ControlPlaneAccessDeniedException>(() =>
            controlPlane.ListTraceSpansAsync());

        Assert.Equal(ControlPlaneErrorCodes.InsufficientPermission, exception.Error.Code);
        Assert.Contains(CloudShellPermissions.Observability.Traces.Read, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ObservabilityQueries_FilterSignalsToReadableResources()
    {
        var logStore = new TestLogStore(
            new LogSource("visible-log", "Visible", "test", "visible", LogSourceKind.Resource, ResourceId: "visible"),
            new LogSource("hidden-log", "Hidden", "test", "hidden", LogSourceKind.Resource, ResourceId: "hidden"));
        var traceStore = new TestTraceStore(
            CreateTraceSpan("visible-trace", "visible"),
            CreateTraceSpan("hidden-trace", "hidden"));
        var metricStore = new TestMetricStore(
            CreateMetricPoint("visible", "visible"),
            CreateMetricPoint("hidden", "hidden"));
        var usageStore = new TestUsageStore(
            CreateUsageSample("resource.cpu.seconds", "visible"),
            CreateUsageSample("resource.cpu.seconds", "hidden"));
        var controlPlane = CreateControlPlane(
            [
                CreateResource("visible", ResourceState.Running),
                CreateResource("hidden", ResourceState.Running)
            ],
            authorization: new PermissionAndResourceAuthorizationService(
                [
                    CloudShellPermissions.Observability.Logs.Read,
                    CloudShellPermissions.Observability.Traces.Read,
                    CloudShellPermissions.Observability.Metrics.Read,
                    CloudShellPermissions.Usage.Read
                ],
                ("visible", CloudShellPermissions.Resources.Read)),
            logStore: logStore,
            traceStore: traceStore,
            metricStore: metricStore,
            usageStore: usageStore);

        var logSources = await controlPlane.ListLogSourcesAsync();
        var spans = await controlPlane.ListTraceSpansAsync();
        var points = await controlPlane.ListMetricPointsAsync();
        var usageSamples = await controlPlane.ListUsageSamplesAsync();
        var usageStatistics = await controlPlane.ListUsageStatisticsAsync();

        Assert.Equal("visible", Assert.Single(logSources).ResourceId);
        Assert.Equal("visible", Assert.Single(spans).ResourceId);
        Assert.Equal("visible", Assert.Single(points).ResourceId);
        Assert.Equal("visible", Assert.Single(usageSamples).ResourceId);
        Assert.Equal("visible", Assert.Single(usageStatistics).ResourceId);
    }

    [Fact]
    public async Task UsageQueries_ReturnRecordedStatisticsForReadableResources()
    {
        var usageStore = new InMemoryUsageStore();
        var now = DateTimeOffset.UtcNow;
        usageStore.AddSamples(
            [
                new UsageSample("resource.cpu.seconds", "visible", 1, now.AddMinutes(-10), "seconds"),
                new UsageSample("resource.cpu.seconds", "visible", 3, now, "seconds"),
                new UsageSample("resource.cpu.seconds", "hidden", 100, now, "seconds")
            ]);
        var controlPlane = CreateControlPlane(
            [
                CreateResource("visible", ResourceState.Running),
                CreateResource("hidden", ResourceState.Running)
            ],
            authorization: new PermissionAndResourceAuthorizationService(
                [CloudShellPermissions.Usage.Read],
                ("visible", CloudShellPermissions.Resources.Read)),
            usageStore: usageStore);

        var samples = await controlPlane.ListUsageSamplesAsync(
            new UsageQuery(ResourceId: "visible", UsageName: "resource.cpu.seconds", MaxSamples: 10));
        var statistics = await controlPlane.ListUsageStatisticsAsync(
            new UsageStatisticsQuery(ResourceId: "visible", UsageName: "resource.cpu.seconds"));

        Assert.Equal(2, samples.Count);
        var statistic = Assert.Single(statistics);
        Assert.Equal("visible", statistic.ResourceId);
        Assert.Equal("resource.cpu.seconds", statistic.Name);
        Assert.Equal("seconds", statistic.Unit);
        Assert.Equal(2, statistic.Count);
        Assert.Equal(4, statistic.Sum);
        Assert.Equal(2, statistic.Average);
        Assert.Equal(1, statistic.Min);
        Assert.Equal(3, statistic.Max);
        Assert.Equal(3, statistic.LatestValue);
    }

    [Fact]
    public async Task RoleReloadRetiresExistingLogSessionEvenAfterPermissionIsRestored()
    {
        const string permission = "Authentication:RolePermissions:Observer:0";
        var config = new ConfigurationManager
        {
            ["Authentication:Mode"] = "Secret",
            ["Authentication:Secret"] = Guid.NewGuid().ToString("N"),
            [permission] = CloudShellPermissions.Observability.Logs.Read
        };
        var services = new ServiceCollection();
        services.AddCloudShellAuthentication(config);
        using var root = services.BuildServiceProvider();
        using var scope = root.CreateScope();
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Observer")], "test"))
        };
        var controlPlane = CreateControlPlane([],
            authorization: scope.ServiceProvider.GetRequiredService<ICloudShellAuthorizationService>(),
            logStore: new TestLogStore(new LogSource("source", "Provider", "test", "provider", LogSourceKind.Provider)));
        var selection = new LogSessionOptions(["source"]);
        await using var session = await controlPlane.OpenLogSessionAsync(selection);
        Assert.NotNull(session);
        config["Authentication:RolePermissions:Other:0"] = CloudShellPermissions.Shell.Read;
        ((IConfigurationRoot)config).Reload();
        Assert.Single(await session.ReadAsync());

        config[permission] = CloudShellPermissions.Shell.Read;
        ((IConfigurationRoot)config).Reload();
        Assert.Equal(LogSourceSessionStatus.Closed, session.Status);
        await Assert.ThrowsAnyAsync<UnauthorizedAccessException>(async () =>
            await controlPlane.OpenLogSessionAsync(selection));

        config[permission] = CloudShellPermissions.Observability.Logs.Read;
        ((IConfigurationRoot)config).Reload();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.ReadAsync());
        await using var oldStream = session.StreamAsync().GetAsyncEnumerator();
        Assert.False(await oldStream.MoveNextAsync());
        await using var fresh = await controlPlane.OpenLogSessionAsync(selection);
        Assert.NotNull(fresh);
        Assert.Single(await fresh.ReadAsync());
    }

    [Fact]
    public async Task LogSourceReads_FilterResourceScopedSourcesToReadableResources()
    {
        var logStore = new TestLogStore(
            new LogSource(
                "visible-log",
                "Visible",
                "test",
                "visible",
                LogSourceKind.Resource,
                ResourceId: "visible",
                Capabilities: LogSourceCapabilities.Read | LogSourceCapabilities.Stream),
            new LogSource(
                "hidden-log",
                "Hidden",
                "test",
                "hidden",
                LogSourceKind.Resource,
                ResourceId: "hidden",
                Capabilities: LogSourceCapabilities.Read | LogSourceCapabilities.Stream),
            new LogSource(
                "provider-log",
                "Provider",
                "test",
                "provider",
                LogSourceKind.Provider,
                Capabilities: LogSourceCapabilities.Read | LogSourceCapabilities.Stream));
        var controlPlane = CreateControlPlane(
            [
                CreateResource("visible", ResourceState.Running),
                CreateResource("hidden", ResourceState.Running)
            ],
            authorization: new PermissionAndResourceAuthorizationService(
                [CloudShellPermissions.Observability.Logs.Read],
                ("visible", CloudShellPermissions.Resources.Read)),
            logStore: logStore);

        var sources = await controlPlane.ListLogSourcesAsync();
        var hiddenSource = await controlPlane.GetLogSourceAsync("hidden-log");
        await using var visibleSession = await controlPlane.OpenLogSessionAsync(
            new LogSessionOptions(["visible-log"]));
        await using var hiddenSession = await controlPlane.OpenLogSessionAsync(
            new LogSessionOptions(["hidden-log"]));
        await using var providerSession = await controlPlane.OpenLogSessionAsync(
            new LogSessionOptions(["provider-log"]));
        Assert.NotNull(visibleSession);
        Assert.NotNull(providerSession);
        var visibleEntries = await visibleSession.ReadAsync();
        var providerEntries = await providerSession.ReadAsync();

        Assert.Collection(
            sources.OrderBy(source => source.Id, StringComparer.OrdinalIgnoreCase),
            source => Assert.Equal("provider-log", source.Id),
            source => Assert.Equal("visible-log", source.Id));
        Assert.Null(hiddenSource);
        Assert.Equal("visible-log", Assert.Single(visibleEntries).Entry.Source);
        Assert.Null(hiddenSession);
        Assert.Equal("provider-log", Assert.Single(providerEntries).Entry.Source);
    }

    [Fact]
    public async Task LogSourceReads_IncludeContainedResourceSourcesWhenParentIsReadable()
    {
        var parentId = "application:api";
        var replicaId = "runtime-container:api:replica-1";
        var logStore = new TestLogStore(
            new LogSource(
                "parent-log",
                "Parent",
                "test",
                "parent",
                LogSourceKind.Resource,
                ResourceId: parentId),
            new LogSource(
                "replica-log",
                "Replica",
                "test",
                "replica",
                LogSourceKind.Resource,
                ResourceId: replicaId),
            new LogSource(
                "unrelated-log",
                "Unrelated",
                "test",
                "unrelated",
                LogSourceKind.Resource,
                ResourceId: "hidden"));
        var controlPlane = CreateControlPlane(
            [
                CreateResource(parentId, ResourceState.Running),
                CreateRuntimeReplicaResource(parentId, 1),
                CreateResource("hidden", ResourceState.Running)
            ],
            authorization: new PermissionAndResourceAuthorizationService(
                [CloudShellPermissions.Observability.Logs.Read],
                (parentId, CloudShellPermissions.Resources.Read)),
            logStore: logStore);

        var parentSources = await controlPlane.ListLogSourcesAsync(new LogQuery(ResourceId: parentId));
        var allSources = await controlPlane.ListLogSourcesAsync();

        Assert.Equal(
            ["parent-log", "replica-log"],
            parentSources
                .Select(source => source.Id)
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToArray());
        Assert.Equal(
            ["parent-log", "replica-log"],
            allSources
                .Select(source => source.Id)
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToArray());
    }

    private static IControlPlane CreateControlPlane(
        IReadOnlyList<Resource> resources,
        IResourceProvider? provider = null,
        IReadOnlyList<ResourceGroup>? groups = null,
        ICloudShellAuthorizationService? authorization = null,
        IReadOnlyDictionary<string, ResourceClass>? resourceTypeClasses = null,
        IReadOnlyList<ResourcePermissionGrant>? permissionGrants = null,
        IReadOnlyList<ResourceIdentityProviderDefinition>? identityProviders = null,
        IReadOnlyList<IResourceIdentityProvisioner>? identityProvisioners = null,
        IReadOnlyList<IResourceIdentityProviderSetupHandler>? identityProviderSetupHandlers = null,
        IReadOnlyList<IResourceIdentityDirectoryProvider>? identityDirectoryProviders = null,
        IReadOnlyList<IResourcePermissionGrantStatusProvider>? permissionGrantStatusProviders = null,
        IReadOnlyList<IResourceOrchestrationDescriptorProvider>? descriptorProviders = null,
        IReadOnlyList<IContainerHostProvider>? containerHostProviders = null,
        IReadOnlyList<IResourceActionAvailabilityProvider>? actionAvailabilityProviders = null,
        Action<ResourceDeclarationStore>? configureDeclarations = null,
        IResourceEventStore? resourceEvents = null,
        IHttpContextAccessor? httpContextAccessor = null,
        ILogStore? logStore = null,
        ITraceStore? traceStore = null,
        IMetricStore? metricStore = null,
        IUsageStore? usageStore = null,
        IReadOnlyList<IResourceProbeEvaluator>? probeEvaluators = null,
        IResourceRecoveryStore? resourceRecoveryStore = null,
        IReadOnlyList<IResourceReplicaSlotMaterializationProvider>? materializationProviders = null,
        IResourceOrchestratorDeploymentStore? deploymentStore = null,
        IDeploymentArtifactStore? deploymentArtifactStore = null,
        DeploymentArtifactOptions? deploymentArtifactOptions = null,
        IResourceEventSink? resourceEventSink = null,
        ICloudShellNotificationStore? notifications = null,
        bool allowLocalPathResourceDefinitions = true)
    {
        provider ??= new TestResourceProvider();
        return CreateControlPlaneHost(
            resources,
            provider,
            groups,
            resourceTypeClasses,
            descriptorProviders,
            containerHostProviders,
            actionAvailabilityProviders,
            probeEvaluators,
            resourceEvents,
            logStore,
            traceStore,
            metricStore,
            usageStore,
            resourceRecoveryStore,
            authorization,
            httpContextAccessor,
            permissionGrants,
            configureDeclarations,
            identityProviders,
            identityProvisioners,
            identityProviderSetupHandlers,
            identityDirectoryProviders,
            permissionGrantStatusProviders,
            materializationProviders,
            deploymentStore,
            deploymentArtifactStore,
            deploymentArtifactOptions,
            resourceEventSink,
            notifications,
            allowLocalPathResourceDefinitions).ControlPlane;
    }

    private static ControlPlaneTestHost CreateControlPlaneHost(
        IReadOnlyList<Resource> resources,
        IResourceProvider? provider = null,
        IReadOnlyList<ResourceGroup>? groups = null,
        IReadOnlyDictionary<string, ResourceClass>? resourceTypeClasses = null,
        IReadOnlyList<IResourceOrchestrationDescriptorProvider>? descriptorProviders = null,
        IReadOnlyList<IContainerHostProvider>? containerHostProviders = null,
        IReadOnlyList<IResourceActionAvailabilityProvider>? actionAvailabilityProviders = null,
        IReadOnlyList<IResourceProbeEvaluator>? probeEvaluators = null,
        IResourceEventStore? resourceEvents = null,
        ILogStore? logStore = null,
        ITraceStore? traceStore = null,
        IMetricStore? metricStore = null,
        IUsageStore? usageStore = null,
        IResourceRecoveryStore? resourceRecoveryStore = null,
        ICloudShellAuthorizationService? authorization = null,
        IHttpContextAccessor? httpContextAccessor = null,
        IReadOnlyList<ResourcePermissionGrant>? permissionGrants = null,
        Action<ResourceDeclarationStore>? configureDeclarations = null,
        IReadOnlyList<ResourceIdentityProviderDefinition>? identityProviders = null,
        IReadOnlyList<IResourceIdentityProvisioner>? identityProvisioners = null,
        IReadOnlyList<IResourceIdentityProviderSetupHandler>? identityProviderSetupHandlers = null,
        IReadOnlyList<IResourceIdentityDirectoryProvider>? identityDirectoryProviders = null,
        IReadOnlyList<IResourcePermissionGrantStatusProvider>? permissionGrantStatusProviders = null,
        IReadOnlyList<IResourceReplicaSlotMaterializationProvider>? materializationProviders = null,
        IResourceOrchestratorDeploymentStore? deploymentStore = null,
        IDeploymentArtifactStore? deploymentArtifactStore = null,
        DeploymentArtifactOptions? deploymentArtifactOptions = null,
        IResourceEventSink? resourceEventSink = null,
        ICloudShellNotificationStore? notifications = null,
        bool allowLocalPathResourceDefinitions = true,
        IServiceScopeFactory? operationScopes = null,
        IResourceAccessPrincipalResolver? accessDirectory = null,
        AccessAudit? accessAudit = null)
    {
        provider ??= new TestResourceProvider();
        var registrations = new TestResourceRegistrationStore(
            resources.Select(resource =>
                new ResourceRegistration(resource.Id, provider.Id, null, DateTimeOffset.UtcNow, resource.DependsOn)));
        var resourceManager = new TestResourceManagerStore(
            resources,
            [provider],
            groups ?? [],
            resourceTypeClasses ?? new Dictionary<string, ResourceClass>());
        var resourceGroups = new TestResourceGroupStore(groups ?? []);
        var declarations = new ResourceDeclarationStore();
        foreach (var grant in permissionGrants ?? [])
        {
            declarations.AddPermissionGrant(grant);
        }

        configureDeclarations?.Invoke(declarations);

        var templates = CreateResourceDefinitionTemplateService();
        var identityProvisioning = new ResourceIdentityProvisioningService(
            declarations,
            registrations,
            new ResourceIdentityProviderCatalog(identityProviders ?? []),
            identityProvisioners ?? []);
        var identityProviderSetup = new ResourceIdentityProviderSetupService(
            declarations,
            new ResourceIdentityProviderCatalog(identityProviders ?? []),
            identityProviderSetupHandlers ?? []);
        var orchestrators = new IResourceOrchestrator[] { new DefaultResourceOrchestrator() };
        var replicaReconciliationStore = new InMemoryResourceReplicaGroupReconciliationStore();
        var deploymentAppliers = new IResourceOrchestratorDeploymentApplier[]
        {
            new DefaultResourceDeploymentService(deploymentStore, replicaReconciliationStore)
        };
        var selectionStore = CreateSelectionStore();
        var orchestration = new ResourceOrchestrationService(
            orchestrators,
            descriptorProviders ?? [],
            resourceManager,
            registrations,
            declarations,
            selectionStore,
            containerHostProviders ?? [],
            actionAvailabilityProviders: actionAvailabilityProviders ?? [],
            resourceEvents: resourceEventSink ?? resourceEvents,
            deploymentStore: deploymentStore);
        var replicaGroupReconciliation = new ResourceReplicaGroupReconciliationService(
            orchestration,
            resourceManager,
            replicaReconciliationStore,
            deploymentStore,
            resourceEventSink ?? resourceEvents,
            materializationProviders);
        var deployments = new ResourceDeploymentService(
            orchestrators,
            deploymentAppliers,
            resourceManager,
            registrations,
            selectionStore,
            resourceEventSink ?? resourceEvents,
            deploymentStore);

        var controlPlane = new InProcessControlPlane(
            resourceManager,
            resourceGroups,
            registrations,
            declarations,
            orchestration,
            deployments,
            replicaGroupReconciliation,
            identityProvisioning,
            identityProviderSetup,
            templates,
            logStore ?? new EmptyLogStore(),
            traceStore ?? new EmptyTraceStore(),
            metricStore ?? new EmptyMetricStore(),
            usageStore ?? new EmptyUsageStore(),
            new InMemoryResourceHealthStore(Options.Create(new ResourceHealthOptions())),
            resourceRecoveryStore ?? new InMemoryResourceRecoveryStore(),
            new ResourceHealthProbeService(
                probeEvaluators ?? [new HttpResourceProbeEvaluator(new TestHttpClientFactory())]),
            new ResourceHealthRefreshCoordinator(),
            CreateSelectionStore(),
            [],
            authorization ?? new AllowAllAuthorizationService(),
            resourceEvents,
            httpContextAccessor,
            new ResourceIdentityProviderCatalog(identityProviders ?? []),
            identityDirectoryProviders ?? [],
            permissionGrantStatusProviders ?? [],
            deploymentArtifacts: deploymentArtifactStore,
            resourceManagerOptions: Options.Create(new ResourceManagerOptions
            {
                AllowLocalPathResourceDefinitions = allowLocalPathResourceDefinitions
            }),
            deploymentArtifactOptions: Options.Create(deploymentArtifactOptions ?? new DeploymentArtifactOptions()),
            resourceEventSink: resourceEventSink,
            notifications: notifications,
            operationScopes: operationScopes,
            accessDirectory: accessDirectory,
            accessAudit: accessAudit);

        return new ControlPlaneTestHost(controlPlane, replicaGroupReconciliation, replicaReconciliationStore);
    }

    private sealed record ControlPlaneTestHost(
        InProcessControlPlane ControlPlane,
        ResourceReplicaGroupReconciliationService ReplicaGroupReconciliation,
        InMemoryResourceReplicaGroupReconciliationStore ReplicaGroupReconciliationStore);

    private static ResourceDefinitionTemplateService CreateResourceDefinitionTemplateService()
    {
        var services = new ServiceCollection();
        var dotnetAppProvider = new AspNetCoreProjectResourceTypeProvider();
        services.AddInMemoryResourceModelGraph();
        services.AddSingleton(AspNetCoreProjectResourceTypeProvider.ClassDefinition);
        services.AddSingleton<GraphResourceTypeProvider>(dotnetAppProvider);
        services.AddSingleton<GraphResourceChangeApplyProvider>(dotnetAppProvider);
        services.AddSingleton<GraphResourceDefinitionApplyProvider>(dotnetAppProvider);
        services.AddResourceModelGraphServices();
        return services.BuildServiceProvider().GetRequiredService<ResourceDefinitionTemplateService>();
    }

    private static GraphResourceTemplate CreateDotnetAppTemplate(
        IReadOnlyDictionary<GraphResourceAttributeId, GraphResourceAttributeValue> attributes,
        string templateName = "local") =>
        new(
            templateName,
            [
                new GraphResourceDefinition(
                    "api",
                    AspNetCoreProjectResourceTypeProvider.ResourceTypeId,
                    ResourceId: "application.dotnet-app:api",
                    ProviderId: AspNetCoreProjectResourceTypeProvider.ProviderId,
                    Attributes: new GraphResourceAttributeValueMap(attributes))
            ]);

    private static IHttpContextAccessor CreateHttpContextAccessor(params Claim[] claims)
    {
        var identity = new ClaimsIdentity(claims, "Test", ClaimTypes.Name, ClaimTypes.Role);
        return new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(identity)
            }
        };
    }

    private static IHttpContextAccessor CreateUnauthenticatedHttpContextAccessor() =>
        new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext()
        };

    private static Resource CreateResource(
        string id,
        ResourceState state,
        IReadOnlyList<string>? dependsOn = null,
        IReadOnlyList<ResourceAction>? actions = null,
        string? name = null,
        string? displayName = null,
        IReadOnlyList<ResourceRecoveryPolicy>? recoveryPolicies = null) =>
        new(
            id,
            name ?? id,
            "Test",
            "Test",
            "local",
            state,
            [],
            "1.0",
            DateTimeOffset.UtcNow,
            dependsOn ?? [],
            Actions: actions ??
            [
                ResourceAction.Start,
                ResourceAction.Stop,
                ResourceAction.Pause,
                ResourceAction.Restart
            ],
            RecoveryPolicies: recoveryPolicies,
            DisplayName: displayName);

    private static Resource CreateRuntimeReplicaResource(string parentResourceId, int replica) =>
        CreateResource($"runtime-container:api:replica-{replica}", ResourceState.Running) with
        {
            ParentResourceId = parentResourceId,
            ResourceClass = ResourceClass.Container,
            Source = ResourceSource.Orchestrator,
            ManagementMode = ResourceManagementMode.RuntimeManaged,
            Visibility = ResourceVisibility.Hidden,
            OwnerResourceId = parentResourceId,
            Attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [ResourceAttributeNames.RuntimeKind] = "containerReplica",
                [ResourceAttributeNames.RuntimeReplicaOrdinal] = replica.ToString(CultureInfo.InvariantCulture),
                [ResourceAttributeNames.RuntimeReplicaCount] = "2"
            }
        };

    private static ResourceHealthCheck CreateLivenessCheck() =>
        new(
            new ResourceProbeSource("test"),
            ResourceProbeType.Liveness,
            "alive");

    private static TraceSpan CreateTraceSpan(string traceId, string resourceId) =>
        new(
            traceId,
            $"{traceId}-span",
            null,
            "GET /test",
            resourceId,
            $"{resourceId}-service",
            "server",
            "ok",
            DateTimeOffset.UtcNow,
            TimeSpan.FromMilliseconds(10));

    private static MetricPoint CreateMetricPoint(string name, string resourceId) =>
        new(
            name,
            resourceId,
            $"{resourceId}-service",
            1,
            DateTimeOffset.UtcNow);

    private static UsageSample CreateUsageSample(string name, string resourceId) =>
        new(
            name,
            resourceId,
            1,
            DateTimeOffset.UtcNow);

    private static async Task<IReadOnlyList<LogEntry>> ReadEntriesAsync(
        IAsyncEnumerable<LogEntry> entries)
    {
        var results = new List<LogEntry>();
        await foreach (var entry in entries)
        {
            results.Add(entry);
        }

        return results;
    }

    private static Resource CreateIdentityResource(string id, string identityName) =>
        CreateResource(id, ResourceState.Running) with
        {
            Identity = new ResourceIdentityBinding("identity:dev", Name: identityName)
        };

    private sealed class TestResourceIdentityDirectoryProvider : IResourceIdentityDirectoryProvider
    {
        public List<ResourceIdentityDirectoryRequest> Requests { get; } = [];

        public string ProviderId => "identity:dev";

        public bool CanQueryDirectory(ResourceIdentityProviderDefinition provider) =>
            string.Equals(provider.Id, ProviderId, StringComparison.OrdinalIgnoreCase);

        public Task<ResourceIdentityDirectoryResult> QueryDirectoryAsync(
            ResourceIdentityDirectoryRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            var principals = new[]
            {
                new ResourcePrincipal(
                    new ResourcePrincipalReference(
                        ResourcePrincipalKind.User,
                        "platform-user",
                        "Platform User",
                        ProviderId),
                    "Platform User",
                    "Directory user",
                    new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["mail"] = "platform@example.local"
                    }),
                new ResourcePrincipal(
                    new ResourcePrincipalReference(
                        ResourcePrincipalKind.Group,
                        "operators",
                        "Operators",
                        ProviderId),
                    "Operators",
                    "Directory group")
            };

            return Task.FromResult(new ResourceIdentityDirectoryResult(
                ProviderId,
                principals
                    .Where(principal =>
                        request.Query.PrincipalKinds.Count == 0 ||
                        request.Query.PrincipalKinds.Contains(principal.Reference.Kind))
                    .Where(principal =>
                        string.IsNullOrWhiteSpace(request.Query.SearchText) ||
                        principal.DisplayName.Contains(request.Query.SearchText, StringComparison.OrdinalIgnoreCase) ||
                        principal.Reference.Id.Contains(request.Query.SearchText, StringComparison.OrdinalIgnoreCase))
                    .ToArray()));
        }
    }

    private static Resource CreateStorageResource(string id) =>
        new(
            id,
            id,
            StorageProviderNames.LocalStorage,
            StorageProviderNames.LocalStorage,
            "local",
            null,
            [],
            StorageMedia.FileSystem,
            DateTimeOffset.UtcNow,
            [],
            TypeId: PlatformResourceProvider.StorageResourceType,
            ResourceClass: ResourceClass.Storage,
            Attributes: new Dictionary<string, string>
            {
                [ResourceAttributeNames.StorageProvider] = StorageProviderNames.LocalStorage,
                [ResourceAttributeNames.StorageMedium] = StorageMedia.FileSystem
            },
            Capabilities:
            [
                new(ResourceCapabilityIds.StorageProvider),
                new(ResourceCapabilityIds.StorageMountProvider)
            ]);

    private static CreateResourceCommand CreateStorageOwnedVolumeCommand() =>
        new(
            PlatformResourceProvider.ProviderId,
            PlatformResourceProvider.VolumeResourceType,
            "volume:data",
            "Data",
            JsonSerializer.SerializeToElement(new VolumeResourceDefinition(
                "volume:data",
                "Data",
                StorageResourceId: "storage:local",
                SubPath: "data")),
            ResourceClass: ResourceClass.Storage);

    private static ClaimsCloudShellAuthorizationService CreateClaimsAuthorization(params Claim[] claims)
    {
        var options = new CloudShellAuthenticationOptions { Enabled = true };
        var identity = new ClaimsIdentity(
            claims,
            "Test",
            ClaimTypes.Name,
            options.RoleClaimType);
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(identity)
        };

        return new ClaimsCloudShellAuthorizationService(
            new HttpContextAccessor { HttpContext = context },
            Options.Create(options));
    }

    private static Claim CreateResourcePermissionClaim(string resourceId, string permission) =>
        new(
            CloudShellAuthenticationOptions.ResourcePermissionClaimType,
            ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue(
                resourceId,
                permission));

    private static ResourceOrchestratorSelectionStore CreateSelectionStore()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(contentRoot);
        return new ResourceOrchestratorSelectionStore(
            new TestHostEnvironment(contentRoot),
            new TestOptionsMonitor<ResourceManagerOptions>(new ResourceManagerOptions()));
    }

    private sealed class TestResourceProvider : IResourceProvider, IResourceProcedureProvider
    {
        public string Id => "test";

        public string DisplayName => "Test";

        public List<string> ExecutedActions { get; } = [];

        public string? FailedActionResourceId { get; init; }

        public string FailureMessage { get; init; } = "Action failed.";

        public IReadOnlyList<Resource> GetResources() => [];

        public Task<ResourceProcedureResult> DeleteAsync(
            ResourceProcedureContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ResourceProcedureResult.Completed($"Deleted {context.Resource.Id}."));

        public Task<ResourceProcedureResult> ExecuteActionAsync(
            ResourceProcedureContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default)
        {
            ExecutedActions.Add($"{context.Resource.Id}:{action.Id}");
            if (string.Equals(context.Resource.Id, FailedActionResourceId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(FailureMessage);
            }

            context.AppendProviderEvent(
                Id,
                "action.executed",
                $"Test provider executed action '{action.Id}'.");
            return Task.FromResult(ResourceProcedureResult.Completed($"Executed {action.Id}."));
        }
    }

    private sealed class RecordingDeploymentArtifactStore : IDeploymentArtifactStore
    {
        public List<string> DeletedResourceIds { get; } = [];

        public DeploymentArtifactStoreStatus GetStatus() =>
            new(false, DeploymentArtifactStoreKinds.Disabled, 0, []);

        public Task<DeploymentArtifactUploadSession> CreateUploadSessionAsync(
            CreateDeploymentArtifactUploadSessionCommand command,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task WriteUploadContentAsync(
            string resourceId,
            string uploadId,
            Stream content,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DeploymentArtifactRevision> CompleteUploadAsync(
            string resourceId,
            CompleteDeploymentArtifactUploadCommand command,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<DeploymentArtifactRevision?> GetRevisionAsync(
            string resourceId,
            string artifactId,
            string revisionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<DeploymentArtifactRevision?>(null);

        public Task<IReadOnlyList<DeploymentArtifactRevision>> ListRevisionsAsync(
            string resourceId,
            string artifactId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DeploymentArtifactRevision>>([]);

        public Task<Stream> OpenRevisionContentAsync(
            string resourceId,
            string artifactId,
            string revisionId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteResourceArtifactsAsync(
            string resourceId,
            CancellationToken cancellationToken = default)
        {
            DeletedResourceIds.Add(resourceId);
            return Task.CompletedTask;
        }
    }

    private sealed class TestOrchestratorServiceProvider(
        ResourceOrchestratorService service) :
        IResourceProvider,
        IResourceProcedureProvider,
        IResourceOrchestratorServiceProcedureProvider
    {
        public string Id => "test";

        public string DisplayName => "Test";

        public List<string> PreparedActions { get; } = [];

        public List<string> ExecutedInstanceActions { get; } = [];

        public List<ResourceOrchestratorServiceProcedureContext> ReconciledRoutingContexts { get; } = [];

        public Func<ResourceOrchestratorServiceInstanceContext, ResourceAction, CancellationToken, Task>? OnExecuteInstanceAsync { get; set; }

        public IReadOnlyList<Resource> GetResources() => [];

        public Task<ResourceProcedureResult> DeleteAsync(
            ResourceProcedureContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ResourceProcedureResult.Completed($"Deleted {context.Resource.Id}."));

        public Task<ResourceProcedureResult> ExecuteActionAsync(
            ResourceProcedureContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ResourceProcedureResult.Completed($"Executed {action.Id}."));

        public bool CanExecuteOrchestratorService(
            Resource resource,
            ResourceAction action) =>
            string.Equals(resource.Id, service.ResourceId, StringComparison.OrdinalIgnoreCase);

        public Task<ResourceOrchestratorService> CreateOrchestratorServiceAsync(
            ResourceProcedureContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(service);

        public Task PrepareOrchestratorServiceAsync(
            ResourceOrchestratorServiceProcedureContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default)
        {
            PreparedActions.Add(action.Id);
            return Task.CompletedTask;
        }

        public Task ReconcileOrchestratorServiceRoutingAsync(
            ResourceOrchestratorServiceProcedureContext context,
            CancellationToken cancellationToken = default)
        {
            ReconciledRoutingContexts.Add(context);
            return Task.CompletedTask;
        }

        public async Task ExecuteOrchestratorServiceInstanceAsync(
            ResourceOrchestratorServiceInstanceContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default)
        {
            ExecutedInstanceActions.Add($"{action.Id}:{context.Instance.Name}");
            if (OnExecuteInstanceAsync is not null)
            {
                await OnExecuteInstanceAsync(context, action, cancellationToken);
            }
        }
    }

    private sealed class TestActionAvailabilityProvider(
        string resourceId,
        string actionId,
        string reason) : IResourceActionAvailabilityProvider
    {
        public string Reason => reason;

        public bool CanEvaluateAction(Resource resource, ResourceAction action) =>
            string.Equals(resource.Id, resourceId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(action.Id, actionId, StringComparison.OrdinalIgnoreCase);

        public Task<string?> GetActionUnavailableReasonAsync(
            ResourceProcedureContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(reason);
    }

    private sealed class StaticProbeEvaluator(
        ResourceHealthStatus status,
        string detail,
        ResourceHealthCheckOutcome outcome = ResourceHealthCheckOutcome.Responded) : IResourceProbeEvaluator
    {
        public int CallCount { get; private set; }

        public bool CanEvaluate(Resource resource, ResourceHealthCheck check) =>
            string.Equals(check.EffectiveSource.Kind, "test", StringComparison.OrdinalIgnoreCase);

        public Task<ResourceHealthCheckResult> EvaluateAsync(
            Resource resource,
            ResourceHealthCheck check,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new ResourceHealthCheckResult(check, status, detail, null, outcome));
        }
    }

    private sealed class ResourceSpecificProbeEvaluator(
        IReadOnlyDictionary<string, ResourceHealthStatus> statuses,
        IReadOnlyDictionary<string, ResourceHealthCheckOutcome>? outcomes = null) : IResourceProbeEvaluator
    {
        public bool CanEvaluate(Resource resource, ResourceHealthCheck check) =>
            string.Equals(check.EffectiveSource.Kind, "test", StringComparison.OrdinalIgnoreCase);

        public Task<ResourceHealthCheckResult> EvaluateAsync(
            Resource resource,
            ResourceHealthCheck check,
            CancellationToken cancellationToken = default)
        {
            var status = statuses.GetValueOrDefault(resource.Id, ResourceHealthStatus.Unknown);
            return Task.FromResult(new ResourceHealthCheckResult(
                check,
                status,
                $"{resource.Id} is {status.ToString().ToLowerInvariant()}",
                null,
                outcomes?.GetValueOrDefault(resource.Id) ?? ResourceHealthCheckOutcome.Responded));
        }
    }

    private sealed class StaticWorkloadDescriptorProvider(
        string resourceId,
        ResourceWorkloadConfiguration workload) : IResourceOrchestrationDescriptorProvider
    {
        public bool CanDescribe(Resource resource) =>
            string.Equals(resource.Id, resourceId, StringComparison.OrdinalIgnoreCase);

        public Task<ResourceOrchestrationDescriptor> DescribeAsync(
            Resource resource,
            ResourceOrchestrationDescriptorContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResourceOrchestrationDescriptor(
                resource.Id,
                resource.EffectiveTypeId,
                resource.DependsOn,
                [],
                resource.Endpoints,
                "1.0",
                JsonSerializer.SerializeToElement(workload)));
    }

    private sealed class StaticContainerHostDescriptorProvider(
        string resourceId,
        ContainerHostDescriptor host) : IResourceOrchestrationDescriptorProvider
    {
        public bool CanDescribe(Resource resource) =>
            string.Equals(resource.Id, resourceId, StringComparison.OrdinalIgnoreCase);

        public Task<ResourceOrchestrationDescriptor> DescribeAsync(
            Resource resource,
            ResourceOrchestrationDescriptorContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResourceOrchestrationDescriptor(
                resource.Id,
                ContainerHostResourceTypes.ContainerHost,
                resource.DependsOn,
                [],
                resource.Endpoints,
                "1.0",
                JsonSerializer.SerializeToElement(host)));
    }

    private sealed class TestResourceIdentityProvisioner(string providerId) : IResourceIdentityProvisioner
    {
        public List<ResourceIdentityProvisioningRequest> Requests { get; } = [];

        public string ProviderId => providerId;

        public bool CanProvision(ResourceIdentityProviderDefinition provider) =>
            string.Equals(provider.Id, ProviderId, StringComparison.OrdinalIgnoreCase);

        public Task<ResourceIdentityProvisioningResult> ProvisionAsync(
            ResourceIdentityProvisioningRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new ResourceIdentityProvisioningResult(request.Provider.Id));
        }
    }

    private sealed class TestResourceIdentityProviderSetupHandler(string providerId) :
        IResourceIdentityProviderSetupHandler
    {
        public List<ResourceIdentityProviderSetupRequest> Requests { get; } = [];

        public string ProviderId => providerId;

        public bool CanSetup(ResourceIdentityProviderDefinition provider) =>
            string.Equals(provider.Id, ProviderId, StringComparison.OrdinalIgnoreCase);

        public Task<ResourceIdentityProviderSetupResult> SetupAsync(
            ResourceIdentityProviderSetupRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new ResourceIdentityProviderSetupResult(request.Provider.Id));
        }
    }

    private sealed class TestCloudShellBuilder : ICloudShellBuilder
    {
        public IServiceCollection Services { get; } = new ServiceCollection();
    }

    private sealed class TestReadOnlyResourceProvider : IResourceProvider
    {
        public string Id => "test";

        public string DisplayName => "Test";

        public IReadOnlyList<Resource> GetResources() => [];
    }

    private sealed class TestImageUpdateResourceProvider : IResourceProvider, IResourceImageUpdateProvider
    {
        public string Id => "test";

        public string DisplayName => "Test";

        public List<string> UpdatedImages { get; } = [];

        public string? FailureMessage { get; init; }

        public IReadOnlyList<Resource> GetResources() => [];

        public bool CanUpdateImage(Resource resource) => true;

        public Task<ResourceProcedureResult> UpdateImageAsync(
            ResourceProcedureContext context,
            string image,
            bool restartIfRunning,
            string? triggeredBy = null,
            CancellationToken cancellationToken = default,
            int? requestedReplicas = null)
        {
            if (!string.IsNullOrWhiteSpace(FailureMessage))
            {
                throw new InvalidOperationException(FailureMessage);
            }

            UpdatedImages.Add($"{context.Resource.Id}:{image}:{restartIfRunning}:{triggeredBy}:{requestedReplicas?.ToString(CultureInfo.InvariantCulture) ?? "unchanged"}");
            return Task.FromResult(ResourceProcedureResult.Completed($"Updated {context.Resource.Id}."));
        }
    }

    private sealed class TestDeploymentImageUpdateResourceProvider :
        IResourceProvider,
        IResourceProcedureProvider,
        IResourceImageUpdateProvider,
        IResourceReplicaUpdateProvider,
        IResourceOrchestratorDeploymentProvider,
        IResourceOrchestratorDeploymentAppliedProvider,
        IResourceOrchestratorDeploymentTearDownProvider,
        IResourceOrchestratorDeploymentFailureProvider,
        IResourceOrchestratorServiceProcedureProvider
    {
        public string Id => "test";

        public string DisplayName => "Test";

        public List<string> UpdatedImages { get; } = [];

        public List<string> UpdatedReplicas { get; } = [];

        public List<string> DescribedDeployments { get; } = [];

        public List<string> DescribedTearDowns { get; } = [];

        public List<string> AppliedDeployments { get; } = [];

        public List<string> FailedDeployments { get; } = [];

        public List<string> ExecutedActions { get; } = [];

        public List<string> PreparedActions { get; } = [];

        public List<string> InstanceActions { get; } = [];

        public bool FailDeploymentInstanceStart { get; init; }

        public bool FailDeploymentInstanceStop { get; init; }

        public int RequestedReplicas { get; private set; } = 2;

        public IReadOnlyList<Resource> GetResources() => [];

        public Task<ResourceProcedureResult> DeleteAsync(
            ResourceProcedureContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ResourceProcedureResult.Completed($"Deleted {context.Resource.Id}."));

        public Task<ResourceProcedureResult> ExecuteActionAsync(
            ResourceProcedureContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default)
        {
            ExecutedActions.Add($"{context.Resource.Id}:{action.Id}");
            return Task.FromResult(ResourceProcedureResult.Completed($"Executed {action.Id} for {context.Resource.Id}."));
        }

        public bool CanUpdateImage(Resource resource) => true;

        public Task<ResourceProcedureResult> UpdateImageAsync(
            ResourceProcedureContext context,
            string image,
            bool restartIfRunning,
            string? triggeredBy = null,
            CancellationToken cancellationToken = default,
            int? requestedReplicas = null)
        {
            RequestedReplicas = Math.Max(1, requestedReplicas ?? 2);
            UpdatedImages.Add($"{context.Resource.Id}:{image}:{restartIfRunning}:{triggeredBy}:{requestedReplicas?.ToString(CultureInfo.InvariantCulture) ?? "unchanged"}");
            return Task.FromResult(ResourceProcedureResult.CompletedWithRuntimeReconciliationRequired(
                $"Updated {context.Resource.Id}.",
                context.Resource.Id,
                "Runtime deployment must be applied."));
        }

        public bool CanUpdateReplicas(Resource resource) => true;

        public Task<ResourceProcedureResult> UpdateReplicasAsync(
            ResourceProcedureContext context,
            int replicas,
            bool restartIfRunning,
            string? triggeredBy = null,
            CancellationToken cancellationToken = default)
        {
            RequestedReplicas = Math.Max(1, replicas);
            UpdatedReplicas.Add($"{context.Resource.Id}:{replicas.ToString(CultureInfo.InvariantCulture)}:{restartIfRunning}:{triggeredBy}");
            return Task.FromResult(ResourceProcedureResult.CompletedWithRuntimeReconciliationRequired(
                $"Updated {context.Resource.Id}.",
                context.Resource.Id,
                "Runtime deployment must be applied."));
        }

        public bool CanDescribeDeployment(Resource resource) => true;

        public Task<ResourceOrchestratorDeployment?> DescribeDeploymentAsync(
            ResourceProcedureContext context,
            CancellationToken cancellationToken = default)
        {
            DescribedDeployments.Add(context.Resource.Id);
            var service = new ResourceOrchestratorService(
                context.Resource.Id,
                "target-service",
                new ResourceWorkloadConfiguration(
                    ResourceWorkloadKind.ContainerImage,
                    "target",
                    Image: "example/api:20260623",
                    Replicas: RequestedReplicas,
                    ReplicasEnabled: true));
            return Task.FromResult<ResourceOrchestratorDeployment?>(new ResourceOrchestratorDeployment(
                "target-deployment",
                "default",
                context.Resource.Id,
                service.Name,
                "revision-2",
                new ResourceOrchestratorDeploymentSpec(service, "revision-2"),
                ResourceOrchestratorDeploymentStatus.Pending));
        }

        public bool CanDescribeDeploymentTearDown(Resource resource) => true;

        public bool CanHandleDeploymentApplied(Resource resource) => true;

        public Task HandleDeploymentAppliedAsync(
            ResourceProcedureContext context,
            ResourceOrchestratorDeploymentApplyResult applyResult,
            CancellationToken cancellationToken = default)
        {
            AppliedDeployments.Add(
                $"{applyResult.Deployment.Id}:{applyResult.Deployment.RevisionId}:{applyResult.Revision.Id}");
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ResourceOrchestratorReplicaGroupTearDownRequest>> DescribeDeploymentTearDownAsync(
            ResourceProcedureContext context,
            ResourceOrchestratorDeploymentApplyResult applyResult,
            CancellationToken cancellationToken = default)
        {
            DescribedTearDowns.Add($"{applyResult.Deployment.Id}:{applyResult.Deployment.RevisionId}");
            if (applyResult.PreviousReplicaGroup is not null)
            {
                return Task.FromResult<IReadOnlyList<ResourceOrchestratorReplicaGroupTearDownRequest>>([]);
            }

            var service = applyResult.Deployment.Spec.Service with
            {
                Workload = applyResult.Deployment.Spec.Service.Workload with
                {
                    Replicas = 1,
                    ReplicasEnabled = false
                },
                RuntimeRevisionId = "revision-1"
            };
            return Task.FromResult<IReadOnlyList<ResourceOrchestratorReplicaGroupTearDownRequest>>(
                [
                    new ResourceOrchestratorReplicaGroupTearDownRequest(
                        service,
                        ResourceOrchestratorReplicaGroups.CreateDefaultReplicaGroup(service),
                        "Retire previous test revision.")
                ]);
        }

        public bool CanHandleDeploymentApplyFailed(Resource resource) => true;

        public Task HandleDeploymentApplyFailedAsync(
            ResourceProcedureContext context,
            ResourceOrchestratorDeployment deployment,
            Exception exception,
            CancellationToken cancellationToken = default)
        {
            FailedDeployments.Add($"{deployment.Id}:{deployment.RevisionId}:{exception.Message}");
            return Task.CompletedTask;
        }

        public bool CanExecuteOrchestratorService(
            Resource resource,
            ResourceAction action) =>
            action.Kind is ResourceActionKind.Start or ResourceActionKind.Stop;

        public Task<ResourceOrchestratorService> CreateOrchestratorServiceAsync(
            ResourceProcedureContext context,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The deployment spec should provide the service.");

        public Task PrepareOrchestratorServiceAsync(
            ResourceOrchestratorServiceProcedureContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default)
        {
            PreparedActions.Add($"{action.Kind.ToString().ToLowerInvariant()}:{context.Service.Name}");
            return Task.CompletedTask;
        }

        public Task ExecuteOrchestratorServiceInstanceAsync(
            ResourceOrchestratorServiceInstanceContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default)
        {
            if (FailDeploymentInstanceStart &&
                action.Kind is ResourceActionKind.Start)
            {
                throw new InvalidOperationException("Deployment instance start failed.");
            }

            if (FailDeploymentInstanceStop &&
                action.Kind is ResourceActionKind.Stop)
            {
                throw new InvalidOperationException("Deployment instance stop failed.");
            }

            InstanceActions.Add(
                $"{action.Kind.ToString().ToLowerInvariant()}:{context.Instance.Name}:{context.Instance.ReplicaOrdinal}/{context.Instance.ReplicaCount}");
            return Task.CompletedTask;
        }
    }

    private sealed class TestReplicaUpdateResourceProvider : IResourceProvider, IResourceReplicaUpdateProvider
    {
        public string Id => "test";

        public string DisplayName => "Test";

        public List<string> UpdatedReplicas { get; } = [];

        public string? FailureMessage { get; init; }

        public IReadOnlyList<Resource> GetResources() => [];

        public bool CanUpdateReplicas(Resource resource) => true;

        public Task<ResourceProcedureResult> UpdateReplicasAsync(
            ResourceProcedureContext context,
            int replicas,
            bool restartIfRunning,
            string? triggeredBy = null,
            CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrWhiteSpace(FailureMessage))
            {
                throw new InvalidOperationException(FailureMessage);
            }

            UpdatedReplicas.Add($"{context.Resource.Id}:{replicas}:{restartIfRunning}:{triggeredBy}");
            return Task.FromResult(ResourceProcedureResult.Completed($"Updated {context.Resource.Id}."));
        }
    }

    private sealed class TestResourceCreationProvider : IResourceCreationProvider, IResourceProcedureProvider
    {
        public string Id => "test";

        public string DisplayName => "Test";

        public ResourceCreationRequest? CreatedRequest { get; private set; }

        public List<string> ExecutedActions { get; } = [];

        public bool FailCreate { get; init; }

        public IReadOnlyList<Resource> GetResources() =>
            CreatedRequest is null
                ? []
                :
                [
                    CreateResource(CreatedRequest.ResourceId, ResourceState.Stopped)
                ];

        public bool CanCreate(ResourceCreationRequest request) =>
            string.Equals(request.ResourceType, "test.resource", StringComparison.OrdinalIgnoreCase);

        public Task CreateAsync(
            ResourceCreationRequest request,
            ResourceCreationContext context,
            CancellationToken cancellationToken = default)
        {
            if (FailCreate)
            {
                throw new InvalidOperationException("Create failed.");
            }

            CreatedRequest = request;
            return context.Registrations.RegisterAsync(
                Id,
                request.ResourceId,
                request.ResourceGroupId,
                cancellationToken: cancellationToken);
        }

        public Task<ResourceProcedureResult> DeleteAsync(
            ResourceProcedureContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ResourceProcedureResult.Completed($"Deleted {context.Resource.Id}."));

        public Task<ResourceProcedureResult> ExecuteActionAsync(
            ResourceProcedureContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default)
        {
            ExecutedActions.Add($"{context.Resource.Id}:{action.Id}");
            return Task.FromResult(ResourceProcedureResult.Completed($"Executed {action.Id}."));
        }
    }

    private sealed class RecordingAspNetCoreProjectRuntimeController(
        AspNetCoreProjectRuntimeStatus status = AspNetCoreProjectRuntimeStatus.Running) :
        IAspNetCoreProjectRuntimeController
    {
        private readonly List<(string ResourceId, GraphResourceOperationId OperationId)> _executedOperations = [];

        public IReadOnlyList<(string ResourceId, GraphResourceOperationId OperationId)> ExecutedOperations =>
            _executedOperations;

        public AspNetCoreProjectRuntimeStatus GetStatus(GraphResource resource) =>
            status;

        public ValueTask<IReadOnlyList<GraphResourceDefinitionDiagnostic>> ExecuteAsync(
            GraphResource resource,
            GraphResourceOperationId operationId,
            CancellationToken cancellationToken = default)
        {
            _executedOperations.Add((resource.EffectiveResourceId, operationId));

            return ValueTask.FromResult<IReadOnlyList<GraphResourceDefinitionDiagnostic>>([]);
        }
    }

    private sealed class TestOrchestratorServiceProcedureProvider :
        IResourceProvider,
        IResourceOrchestratorServiceProcedureProvider
    {
        public string Id => "test.orchestrator-service";

        public string DisplayName => "Test orchestrator service";

        public List<string> PreparedActions { get; } = [];

        public List<string> InstanceActions { get; } = [];

        public IReadOnlyList<Resource> GetResources() => [];

        public bool CanExecuteOrchestratorService(
            Resource resource,
            ResourceAction action) =>
            action.Kind is ResourceActionKind.Start or ResourceActionKind.Stop or ResourceActionKind.Restart;

        public Task<ResourceOrchestratorService> CreateOrchestratorServiceAsync(
            ResourceProcedureContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResourceOrchestratorService(
                context.Resource.Id,
                "api",
                new ResourceWorkloadConfiguration(
                    ResourceWorkloadKind.ContainerImage,
                    "API",
                    Image: "example/api:latest",
                    Replicas: 3)));

        public Task PrepareOrchestratorServiceAsync(
            ResourceOrchestratorServiceProcedureContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default)
        {
            PreparedActions.Add($"{action.Kind.ToString().ToLowerInvariant()}:{context.Service.Name}");
            return Task.CompletedTask;
        }

        public Task ExecuteOrchestratorServiceInstanceAsync(
            ResourceOrchestratorServiceInstanceContext context,
            ResourceAction action,
            CancellationToken cancellationToken = default)
        {
            InstanceActions.Add(
                $"{action.Kind.ToString().ToLowerInvariant()}:{context.Instance.Name}:{context.Instance.ReplicaOrdinal}/{context.Instance.ReplicaCount}");
            return Task.CompletedTask;
        }
    }

    private sealed class TestResourceManagerStore(
        IReadOnlyList<Resource> resources,
        IReadOnlyList<IResourceProvider> providers,
        IReadOnlyList<ResourceGroup> groups,
        IReadOnlyDictionary<string, ResourceClass> resourceTypeClasses) : IResourceManagerStore
    {
        public IReadOnlyList<IResourceProvider> Providers => providers;

        public IReadOnlyList<ResourceGroup> GetResourceGroups() => groups;

        public IReadOnlyList<Resource> GetAvailableResources() =>
            resources
                .Concat(providers.SelectMany(provider => provider.GetResources()))
                .GroupBy(resource => resource.Id, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .ToArray();

        public IReadOnlyList<Resource> GetResources() => GetAvailableResources();

        public IReadOnlyList<ResourceModelDiagnostic> GetResourceModelDiagnostics() => [];

        public ResourceClass? GetResourceTypeClass(string resourceType) =>
            resourceTypeClasses.GetValueOrDefault(resourceType);

        public Resource? GetResource(string id) =>
            GetResources().FirstOrDefault(resource => string.Equals(resource.Id, id, StringComparison.OrdinalIgnoreCase));

        public IReadOnlyList<Resource> GetChildren(string resourceId) =>
            GetResources()
                .Where(resource => string.Equals(resource.ParentResourceId, resourceId, StringComparison.OrdinalIgnoreCase))
                .ToArray();

        public ResourceGroup? GetGroupForResource(string resourceId) =>
            groups.FirstOrDefault(group => group.ResourceIds.Contains(resourceId, StringComparer.OrdinalIgnoreCase));

        public bool IsRegistered(string resourceId) =>
            GetResources().Any(resource => string.Equals(resource.Id, resourceId, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class TestResourceRegistrationStore(IEnumerable<ResourceRegistration> registrations) :
        IResourceRegistrationStore
    {
        private readonly Dictionary<string, ResourceRegistration> _registrations = registrations.ToDictionary(
            registration => registration.ResourceId,
            StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<ResourceRegistration> GetRegistrations() => _registrations.Values.ToArray();

        public ResourceRegistration? GetRegistration(string resourceId) =>
            _registrations.GetValueOrDefault(resourceId);

        public Task RegisterAsync(
            string providerId,
            string resourceId,
            string? resourceGroupId = null,
            IReadOnlyList<string>? dependsOn = null,
            CancellationToken cancellationToken = default)
        {
            _registrations[resourceId] = new ResourceRegistration(
                resourceId,
                providerId,
                resourceGroupId,
                DateTimeOffset.UtcNow,
                dependsOn ?? []);
            return Task.CompletedTask;
        }

        public Task RemoveAsync(
            string resourceId,
            CancellationToken cancellationToken = default)
        {
            _registrations.Remove(resourceId);
            return Task.CompletedTask;
        }

        public Task AssignToGroupAsync(
            string resourceId,
            string? resourceGroupId,
            IReadOnlyList<string>? dependsOn = null,
            CancellationToken cancellationToken = default)
        {
            var existing = GetRegistration(resourceId) ??
                new ResourceRegistration(resourceId, "test", null, DateTimeOffset.UtcNow, []);
            _registrations[resourceId] = existing with
            {
                ResourceGroupId = resourceGroupId,
                DependsOn = dependsOn ?? existing.DependsOn
            };
            return Task.CompletedTask;
        }

        public Task SetDependenciesAsync(
            string resourceId,
            IReadOnlyList<string> dependsOn,
            CancellationToken cancellationToken = default)
        {
            var existing = GetRegistration(resourceId) ??
                new ResourceRegistration(resourceId, "test", null, DateTimeOffset.UtcNow, []);
            _registrations[resourceId] = existing with
            {
                DependsOn = dependsOn
            };
            return Task.CompletedTask;
        }

        public Task SetIdentityAsync(
            string resourceId,
            ResourceIdentityBinding? identity,
            CancellationToken cancellationToken = default)
        {
            var existing = GetRegistration(resourceId) ??
                new ResourceRegistration(resourceId, "test", null, DateTimeOffset.UtcNow, []);
            _registrations[resourceId] = existing with
            {
                Identity = identity
            };
            return Task.CompletedTask;
        }
    }

    private sealed class TestResourceGroupStore(IReadOnlyList<ResourceGroup> groups) : IResourceGroupStore
    {
        public IReadOnlyList<ResourceGroup> GetResourceGroups() => groups;

        public ResourceGroup? GetGroupForResource(string resourceId) =>
            groups.FirstOrDefault(group =>
                group.ResourceIds.Contains(resourceId, StringComparer.OrdinalIgnoreCase));

        public Task<ResourceGroup> CreateAsync(
            string name,
            string description,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResourceGroup(Guid.NewGuid().ToString("N"), name, description, []));
    }

    private sealed class EmptyLogStore : ILogStore
    {
        public IReadOnlyList<ILogProvider> Providers => [];

        public IReadOnlyList<LogSource> GetLogSources() => [];

        public ValueTask<ILogSession?> OpenLogSessionAsync(
            IReadOnlyList<string> logSourceIds,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ILogSession?>(null);
    }

    private sealed class EmptyTraceStore : ITraceStore
    {
        public IReadOnlyList<TraceSpan> GetSpans(
            string? resourceId = null,
            string? traceId = null,
            int maxSpans = 200,
            TelemetryScope? scope = null) => [];

        public void AddSpans(IEnumerable<TraceSpan> spans)
        {
        }
    }

    private sealed class EmptyMetricStore : IMetricStore
    {
        public IReadOnlyList<MetricPoint> GetPoints(
            string? resourceId = null,
            string? metricName = null,
            int maxPoints = 200,
            TelemetryScope? scope = null) => [];

        public void AddPoints(IEnumerable<MetricPoint> points)
        {
        }
    }

    private sealed class EmptyUsageStore : IUsageStore
    {
        public IReadOnlyList<UsageSample> GetSamples(
            string? resourceId = null,
            string? usageName = null,
            int maxSamples = 200,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null) => [];

        public IReadOnlyList<UsageStatistic> GetStatistics(
            string? resourceId = null,
            string? usageName = null,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            int maxStatistics = 200) => [];

        public void AddSamples(IEnumerable<UsageSample> samples)
        {
        }
    }

    private sealed class TestLogStore(params LogSource[] sources) : ILogStore
    {
        public IReadOnlyList<ILogProvider> Providers => [];

        public IReadOnlyList<LogSource> GetLogSources() => sources;

        public ValueTask<ILogSession?> OpenLogSessionAsync(
            IReadOnlyList<string> logSourceIds,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<ILogSession?>(
                logSourceIds.Count > 0 && logSourceIds.All(id =>
                    sources.Any(source => string.Equals(source.Id, id, StringComparison.OrdinalIgnoreCase)))
                    ? new TestLogSession(logSourceIds)
                    : null);
        }
    }

    private sealed class TestLogSession(IReadOnlyList<string> sourceIds) : ILogSession
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");

        public IReadOnlyList<string> SourceIds { get; } = sourceIds.ToArray();

        public LogSourceSessionStatus Status { get; private set; } = LogSourceSessionStatus.Active;

        public Task<IReadOnlyList<LogSessionEntry>> ReadAsync(
            int maxEntries = 200,
            DateTimeOffset? before = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogSessionEntry>>(
                SourceIds.Take(maxEntries).Select(CreateEntry).ToArray());

        public async IAsyncEnumerable<LogSessionEntry> StreamAsync(
            int initialEntries = 50,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            foreach (var sourceId in SourceIds.Take(initialEntries))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return CreateEntry(sourceId);
            }
        }

        public ValueTask DisposeAsync()
        {
            Status = LogSourceSessionStatus.Closed;
            return ValueTask.CompletedTask;
        }

        private static LogSessionEntry CreateEntry(string sourceId) =>
            new(sourceId, new LogEntry(DateTimeOffset.UtcNow, $"{sourceId} entry", Source: sourceId));
    }

    private sealed class TestTraceStore(params TraceSpan[] spans) : ITraceStore
    {
        public IReadOnlyList<TraceSpan> GetSpans(
            string? resourceId = null,
            string? traceId = null,
            int maxSpans = 200,
            TelemetryScope? scope = null) =>
            spans
                .Where(span => string.IsNullOrWhiteSpace(resourceId) ||
                    string.Equals(span.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase))
                .Where(span => string.IsNullOrWhiteSpace(traceId) ||
                    string.Equals(span.TraceId, traceId, StringComparison.OrdinalIgnoreCase))
                .Take(maxSpans)
                .ToArray();

        public void AddSpans(IEnumerable<TraceSpan> spans)
        {
        }
    }

    private sealed class TestMetricStore(params MetricPoint[] points) : IMetricStore
    {
        public IReadOnlyList<MetricPoint> GetPoints(
            string? resourceId = null,
            string? metricName = null,
            int maxPoints = 200,
            TelemetryScope? scope = null) =>
            points
                .Where(point => string.IsNullOrWhiteSpace(resourceId) ||
                    string.Equals(point.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase))
                .Where(point => string.IsNullOrWhiteSpace(metricName) ||
                    string.Equals(point.Name, metricName, StringComparison.OrdinalIgnoreCase))
                .Take(maxPoints)
                .ToArray();

        public void AddPoints(IEnumerable<MetricPoint> points)
        {
        }
    }

    private sealed class TestUsageStore(params UsageSample[] samples) : IUsageStore
    {
        public IReadOnlyList<UsageSample> GetSamples(
            string? resourceId = null,
            string? usageName = null,
            int maxSamples = 200,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null) =>
            Query(resourceId, usageName, from, to)
                .Take(maxSamples)
                .ToArray();

        public IReadOnlyList<UsageStatistic> GetStatistics(
            string? resourceId = null,
            string? usageName = null,
            DateTimeOffset? from = null,
            DateTimeOffset? to = null,
            int maxStatistics = 200) =>
            Query(resourceId, usageName, from, to)
                .GroupBy(sample => new { sample.ResourceId, sample.Name, sample.Unit })
                .Select(group =>
                {
                    var ordered = group.OrderBy(sample => sample.Timestamp).ToArray();
                    var values = ordered.Select(sample => sample.Value).ToArray();
                    return new UsageStatistic(
                        group.Key.ResourceId,
                        group.Key.Name,
                        group.Key.Unit,
                        ordered.Length,
                        values.Sum(),
                        values.Average(),
                        values.Min(),
                        values.Max(),
                        ordered[^1].Value,
                        ordered[0].Timestamp,
                        ordered[^1].Timestamp);
                })
                .Take(maxStatistics)
                .ToArray();

        public void AddSamples(IEnumerable<UsageSample> samples)
        {
        }

        private IEnumerable<UsageSample> Query(
            string? resourceId,
            string? usageName,
            DateTimeOffset? from,
            DateTimeOffset? to) =>
            samples
                .Where(sample => string.IsNullOrWhiteSpace(resourceId) ||
                    string.Equals(sample.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase))
                .Where(sample => string.IsNullOrWhiteSpace(usageName) ||
                    string.Equals(sample.Name, usageName, StringComparison.OrdinalIgnoreCase))
                .Where(sample => from is null || sample.Timestamp >= from)
                .Where(sample => to is null || sample.Timestamp <= to);
    }

    private sealed class StaticReplicaSlotMaterializationProvider(
        IReadOnlySet<int> slots) : IResourceReplicaSlotMaterializationProvider
    {
        public bool CanGetMaterializedReplicaSlots(
            Resource resource,
            ResourceOrchestratorReplicaGroup replicaGroup) => true;

        public Task<IReadOnlySet<int>> GetMaterializedReplicaSlotsAsync(
            Resource resource,
            ResourceOrchestratorReplicaGroup replicaGroup,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(slots);
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private sealed class TestPermissionGrantStatusProvider(
        string providerId,
        ResourcePermissionGrantEffectivenessState state,
        string detail) : IResourcePermissionGrantStatusProvider
    {
        public string ProviderId => providerId;

        public bool CanGetStatus(ResourcePermissionGrantStatusRequest request) => true;

        public Task<ResourcePermissionGrantStatus> GetStatusAsync(
            ResourcePermissionGrantStatusRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ResourcePermissionGrantStatus(
                request.Grant,
                state,
                detail,
                providerId,
                DateTimeOffset.UtcNow));
    }

    private sealed class AllowAllAuthorizationService : ICloudShellAuthorizationService
    {
        public bool IsAuthenticated => true;

        public bool HasPermission(string permission) => true;

        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => true;

        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) => true;
    }

    private sealed class DenyAuthorizationService : ICloudShellAuthorizationService
    {
        public bool IsAuthenticated => true;

        public bool HasPermission(string permission) => false;

        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => false;

        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) => false;
    }

    private sealed class PermissionAuthorizationService(params string[] permissions) : ICloudShellAuthorizationService
    {
        private readonly HashSet<string> permissions = new(permissions, StringComparer.OrdinalIgnoreCase);

        public bool IsAuthenticated => true;

        public bool HasPermission(string permission) => permissions.Contains(permission);

        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => HasPermission(permission);

        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) =>
            HasPermission(permission);
    }

    private sealed class ResourceScopedAuthorizationService(
        params (string ResourceId, string Permission)[] grants) : ICloudShellAuthorizationService
    {
        private readonly HashSet<string> grants = new(
            grants.Select(grant => CreateKey(grant.ResourceId, grant.Permission)),
            StringComparer.OrdinalIgnoreCase);

        public bool IsAuthenticated => true;

        public bool HasPermission(string permission) => false;

        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) => false;

        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) =>
            grants.Contains(CreateKey(resourceId, permission));

        private static string CreateKey(string resourceId, string permission) =>
            $"{resourceId}\n{permission}";
    }

    private sealed class PermissionAndResourceAuthorizationService(
        IReadOnlyList<string> permissions,
        params (string ResourceId, string Permission)[] grants) : ICloudShellAuthorizationService
    {
        private readonly HashSet<string> permissions = new(permissions, StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> grants = new(
            grants.Select(grant => CreateKey(grant.ResourceId, grant.Permission)),
            StringComparer.OrdinalIgnoreCase);

        public bool IsAuthenticated => true;

        public bool HasPermission(string permission) => permissions.Contains(permission);

        public bool CanAccessResourceGroup(string? resourceGroupId, string permission) =>
            HasPermission(permission);

        public bool CanAccessResource(string resourceId, string? resourceGroupId, string permission) =>
            grants.Contains(CreateKey(resourceId, permission));

        private static string CreateKey(string resourceId, string permission) =>
            $"{resourceId}\n{permission}";
    }

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;

        public string ApplicationName { get; set; } = "CloudShell.ControlPlane.Tests";

        public string ContentRootPath { get; set; } = contentRootPath;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class TestOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
