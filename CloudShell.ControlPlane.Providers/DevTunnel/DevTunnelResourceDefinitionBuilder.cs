namespace CloudShell.ControlPlane.Providers;

public sealed class DevTunnelResourceDefinitionBuilder(string name) : ResourceDefinitionBuilder<DevTunnelResourceDefinitionBuilder>(name)
{
    protected override ResourceTypeId TypeId => DevTunnelResourceTypeProvider.ResourceTypeId;
    protected override string ProviderId => DevTunnelResourceTypeProvider.ProviderId;
    public DevTunnelResourceDefinitionBuilder WithTemporaryUrl() =>
        SetScalarAttribute("tunnel.urlMode", "temporary").RemoveAttribute("tunnel.reservationId");
    public DevTunnelResourceDefinitionBuilder WithReservedUrl(string reservationId)
    {
        var configuration = new EndpointTunnelConfiguration("reserved", reservationId);
        if (configuration.Validate() is { } error) throw new ArgumentException(error, nameof(reservationId));
        return SetScalarAttribute("tunnel.urlMode", "reserved").SetScalarAttribute("tunnel.reservationId", reservationId);
    }
    public DevTunnelResourceDefinitionBuilder WithRestrictedAccess() => SetScalarAttribute("tunnel.access", "restricted");
    public DevTunnelResourceDefinitionBuilder WithPublicAccess() => SetScalarAttribute("tunnel.access", "public");
    public DevTunnelResourceDefinitionBuilder WithAnonymousAccess(bool enabled = true) =>
        SetScalarAttribute(DevTunnelResourceTypeProvider.Attributes.AllowAnonymous, enabled)
            .SetScalarAttribute("tunnel.access", enabled ? "public" : "restricted");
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
