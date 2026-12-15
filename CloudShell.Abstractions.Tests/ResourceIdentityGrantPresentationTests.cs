using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Pages.Resources;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceIdentityGrantPresentationTests
{
    [Theory]
    [InlineData(null, 1)]
    [InlineData("api-client", 2)]
    public async Task OutboundGrantsIncludeDefaultAndConfiguredIdentity(string? identityName, int expectedCount)
    {
        var manager = DispatchProxy.Create<IResourceManager, GrantManager>();
        var proxy = (GrantManager)(object)manager;
        var component = new GeneratedResourceIdentity();
        Set(component, "ResourceManager", manager);
        Set(component, "Resource", new Resource(
            "api", "API", "Application", "test", "local", ResourceState.Running,
            [], "1", DateTimeOffset.UtcNow, [], Identity: new("test", Name: identityName)));

        var grants = await Load(component);

        Assert.Equal(expectedCount, grants.Count);
        Assert.Contains(grants, grant => grant.Permission == "settings/read");
        Assert.DoesNotContain(grants, grant => grant.TargetResourceId == "unrelated");
        Assert.Equal(expectedCount, proxy.Reads);
        if (identityName is not null)
        {
            Assert.Contains(grants, grant => grant.Permission == "secrets/read");
        }
    }

    [Fact]
    public async Task ResourceWithoutIdentityDoesNotQueryGrants()
    {
        var manager = DispatchProxy.Create<IResourceManager, GrantManager>();
        var component = new GeneratedResourceIdentity();
        Set(component, "ResourceManager", manager);
        Set(component, "Resource", new Resource(
            "network", "Network", "Network", "test", "local", null,
            [], "1", DateTimeOffset.UtcNow, []));

        Assert.Empty(await Load(component));
        Assert.Equal(0, ((GrantManager)(object)manager).Reads);
    }

    private static void Set(object component, string property, object value) =>
        typeof(GeneratedResourceIdentity).GetProperty(property, BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(component, value);

    private static Task<IReadOnlyList<ResourcePermissionGrant>> Load(object component) =>
        (Task<IReadOnlyList<ResourcePermissionGrant>>)typeof(GeneratedResourceIdentity)
            .GetMethod("LoadOutboundPermissionGrantsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(component, [typeof(GeneratedResourceIdentity).GetProperty("Resource", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component)])!;

    public class GrantManager : DispatchProxy
    {
        public int Reads;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != "ListResourcePermissionGrantsAsync")
                throw new NotSupportedException(method?.Name);

            Reads++;
            var query = (ResourcePermissionGrantQuery)args![0]!;
            ResourcePermissionGrant[] grants =
            [
                new(ResourcePrincipalReference.ForResourceIdentity("api"), "settings", "settings/read"),
                new(ResourcePrincipalReference.ForResourceIdentity("api", "api-client"), "vault", "secrets/read"),
                new(ResourcePrincipalReference.ForResourceIdentity("other"), "unrelated", "unrelated/read")
            ];
            return Task.FromResult<IReadOnlyList<ResourcePermissionGrant>>(grants
                .Where(grant => grant.Principal.Id == query.Principal?.Id).ToArray());
        }
    }
}
