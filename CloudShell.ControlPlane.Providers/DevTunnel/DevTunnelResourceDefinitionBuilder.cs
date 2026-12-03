namespace CloudShell.ControlPlane.Providers;

public sealed class DevTunnelResourceDefinitionBuilder(string name) : ResourceDefinitionBuilder<DevTunnelResourceDefinitionBuilder>(name)
{
    protected override ResourceTypeId TypeId => DevTunnelResourceTypeProvider.ResourceTypeId;
    protected override string ProviderId => DevTunnelResourceTypeProvider.ProviderId;
    public DevTunnelResourceDefinitionBuilder WithAnonymousAccess(bool enabled = true) =>
        SetScalarAttribute(DevTunnelResourceTypeProvider.Attributes.AllowAnonymous, enabled);
}

public static class DevTunnelResourceDefinitionBuilderExtensions
{
    public static DevTunnelResourceDefinitionBuilder AddDevTunnels(this ResourceGraphBuilder graph, string name)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var builder = new DevTunnelResourceDefinitionBuilder(name);
        graph.AddResourceTypeDefinition(new DevTunnelResourceTypeProvider().TypeDefinition);
        graph.Add(builder);
        return builder;
    }
}
