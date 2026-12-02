using System.Net;

namespace CloudShell.ControlPlane.Providers;

public sealed record ContainerHostConnectivity(string? ServiceHost, string? PortBindAddress)
{
    public static ContainerHostConnectivity Local { get; } = new(null, null);

    public static ContainerHostConnectivity Resolve(
        string? dockerEndpoint,
        string? serviceHost,
        string? portBindAddress)
    {
        var host = Optional(serviceHost);
        if (host is not null && Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            throw new InvalidOperationException("The container host service hostname must be a DNS name or IP address.");
        }

        var bind = Optional(portBindAddress);
        if (bind is not null)
        {
            if (!IPAddress.TryParse(bind, out var address))
            {
                throw new InvalidOperationException("The container host port bind address must be an IP address.");
            }

            bind = address.ToString();
        }

        if (Uri.TryCreate(dockerEndpoint, UriKind.Absolute, out var endpoint) &&
            endpoint.Scheme is "ssh" or "tcp" or "http" or "https" &&
            !endpoint.IsLoopback &&
            endpoint.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
        {
            host ??= endpoint.Host.Trim('[', ']');
            bind ??= endpoint.HostNameType == UriHostNameType.IPv6 ? "::" : "0.0.0.0";
        }

        return new(host, bind);
    }

    public string FormatPort(int hostPort, int containerPort, string localAddress = "127.0.0.1")
    {
        var address = PortBindAddress ?? localAddress;
        return FormattableString.Invariant($"{FormatHost(address)}:{hostPort}:{containerPort}");
    }

    public string ServiceUrl(string scheme, int port) =>
        new UriBuilder(scheme, ServiceHost ?? "localhost", port).Uri.GetLeftPart(UriPartial.Authority);

    public string? ResolveServiceHost(string? requestedHost)
    {
        var requested = Optional(requestedHost);
        return ServiceHost is not null &&
            (requested is null || requested.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                IPAddress.TryParse(requested, out var address) && IPAddress.IsLoopback(address))
            ? ServiceHost
            : requested;
    }

    public static string FormatHost(string host) =>
        host.Contains(':') && !host.StartsWith('[') ? $"[{host}]" : host;

    internal static ContainerHostConnectivity ForServiceDiscovery(
        ResourceState resource,
        IContainerHostCommandPlatform? commandPlatform)
    {
        if (resource.TypeId == SqlServerResourceTypeProvider.ResourceTypeId ||
            resource.TypeId == RabbitMQResourceTypeProvider.ResourceTypeId ||
            resource.TypeId == ContainerApplicationResourceTypeProvider.ResourceTypeId &&
            resource.ResourceAttributes.ContainsKey(ContainerApplicationResourceTypeProvider.Attributes.ContainerImage))
        {
            return commandPlatform?.CreatePlan(resource.EffectiveResourceId).Connectivity ?? Local;
        }

        return Local;
    }

    private static string? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
