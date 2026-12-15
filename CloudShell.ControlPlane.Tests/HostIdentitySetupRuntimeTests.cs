using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceManager.Identity;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ResourceModel;
using Microsoft.Extensions.DependencyInjection;
using GraphState = CloudShell.ResourceModel.ResourceState;

namespace CloudShell.ControlPlane.Tests;

public sealed class HostIdentitySetupRuntimeTests
{
    [Fact]
    public async Task GraphSetup_InvokesHostHandlerAndProjectsRequiredPermission()
    {
        var handler = new Handler();
        using var services = Services(handler);
        var resource = Resource("identity:test");
        var bridge = services.GetRequiredService<IIdentityProvisioningSetupHandler>();
        Assert.Empty(await bridge.SetupAsync(resource));
        Assert.Equal(1, handler.Calls);
        var action = Assert.Single(ResourceModelResourceManagerMapper.ToResourceManagerResource(resource).ResourceActions);
        Assert.Equal(CloudShell.Abstractions.Authorization.ResourceIdentityProvisioningOperationPermissions.ProvisionIdentities, action.RequiredPermission);
    }

    [Theory]
    [InlineData("identity:other", "cloudshell.identity-provisioning:test")]
    [InlineData("identity:test", "cloudshell.identity-provisioning:other")]
    public async Task GraphSetup_RefusesUnattachedOrMismatchedProvider(string providerId, string resourceId)
    {
        var handler = new Handler();
        using var services = Services(handler);
        var result = await services.GetRequiredService<IIdentityProvisioningSetupHandler>()
            .SetupAsync(Resource(providerId, resourceId));
        Assert.Equal(ResourceDefinitionDiagnosticSeverity.Error, Assert.Single(result).Severity);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task GraphSetup_FallsBackToHostAttachmentWhenIdIsOmitted()
    {
        var handler = new Handler();
        using var services = Services(handler);
        Assert.Empty(await services.GetRequiredService<IIdentityProvisioningSetupHandler>().SetupAsync(Resource(null)));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task GraphSetup_MissingHandlerAndProviderFailureAreErrorsWithoutExceptionDetails()
    {
        using var missing = Services(null);
        Assert.Equal(ResourceDefinitionDiagnosticSeverity.Error, Assert.Single(await missing
            .GetRequiredService<IIdentityProvisioningSetupHandler>().SetupAsync(Resource("identity:test"))).Severity);
        using var failing = Services(new Handler { Throw = true });
        var diagnostic = Assert.Single(await failing.GetRequiredService<IIdentityProvisioningSetupHandler>()
            .SetupAsync(Resource("identity:test")));
        Assert.Equal(ResourceDefinitionDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.DoesNotContain("private-token", diagnostic.Message);
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await failing
            .GetRequiredService<IIdentityProvisioningSetupHandler>().SetupAsync(Resource(null), new CancellationToken(true)));
    }

    private static ServiceProvider Services(Handler? handler)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new ResourceDeclarationStore());
        services.AddSingleton(new ResourceIdentityProviderCatalog([new("identity:test", "Test", ResourceIdentityProviderKind.Oidc,
            ProvisioningResourceId: "cloudshell.identity-provisioning:test")]));
        if (handler is not null) services.AddSingleton<IResourceIdentityProviderSetupHandler>(handler);
        services.AddScoped<ResourceIdentityProviderSetupService>();
        services.AddScoped<IResourceIdentityProviderSetupCoordinator>(provider => provider.GetRequiredService<ResourceIdentityProviderSetupService>());
        services.AddIdentityProvisioningResourceType();
        services.AddBuiltInResourceModelRuntimeAdapters();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static CloudShell.ResourceModel.Resource Resource(string? providerId, string resourceId = "cloudshell.identity-provisioning:test")
    {
        var provider = new IdentityProvisioningResourceTypeProvider();
        var attributes = new Dictionary<ResourceAttributeId, ResourceAttributeValue>
        { [IdentityProvisioningResourceTypeProvider.Attributes.IdentityProvider] = "Test" };
        if (providerId is not null) attributes[IdentityProvisioningResourceTypeProvider.Attributes.IdentityProviderId] = providerId;
        return new ResourceResolver([IdentityProvisioningResourceTypeProvider.ClassDefinition], [provider.TypeDefinition])
            .Resolve(new GraphState("test", provider.TypeId, ResourceId: resourceId, Attributes: attributes));
    }

    private sealed class Handler : IResourceIdentityProviderSetupHandler
    {
        public string ProviderId => "test";
        public int Calls { get; private set; }
        public bool Throw { get; init; }
        public bool CanSetup(ResourceIdentityProviderDefinition provider) => provider.Id == "identity:test";
        public Task<ResourceIdentityProviderSetupResult> SetupAsync(ResourceIdentityProviderSetupRequest request, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Throw) throw new InvalidOperationException("private-token");
            return Task.FromResult(new ResourceIdentityProviderSetupResult(request.Provider.Id));
        }
    }
}
