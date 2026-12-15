using CloudShell.Components;
using CloudShell.Hosting.ResourceManager;
using CloudShell.ResourceModel;
using Resource = CloudShell.Abstractions.ResourceManager.Resource;

namespace CloudShell.ControlPlane.Providers.UI.Shared.Pages;

/// <summary>Non-secret browser-tab draft for the provider's runtime creation flows.</summary>
public sealed class ProviderCreationDraft : CloudShell.Components.IResourceTagDraft
{
    public Dictionary<string, string> Tags { get; set; } = new();
    public string Name { get; set; } = "";
    public string GroupId { get; set; } = "";
    public ResourceRegistrationGroupDraft Group { get; set; } = new();
    public string RuntimeResourceId { get; set; } = "";
    public string Image { get; set; } = "";
    public int Replicas { get; set; } = 1;
    public string Version { get; set; } = "";
    public string Edition { get; set; } = "";
    public string DatabaseName { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string ServiceHost { get; set; } = "";
    public string PortBindAddress { get; set; } = "";
    public bool ManagementUi { get; set; } = true;

    public static bool IsHost(string type) => type is "docker.host" or "cloudshell.container-host";
    public static bool IsContainer(string type) => type is "application.container-app" or "docker.container";
    public static bool IsSupported(string type) => IsHost(type) || IsContainer(type) ||
        type is "application.sql-server" or "application.sql-database" or "application.rabbitmq";
    public static bool AcceptsDependency(string type, Resource resource) => type == "application.sql-database"
        ? resource.EffectiveTypeId == "application.sql-server"
        : IsHost(resource.EffectiveTypeId);
    public string? ValidateBasics() => string.IsNullOrWhiteSpace(Name) ? "Name is required." : Group.Validate();

    public string? ValidateRuntime(string type, IReadOnlyList<Resource> resources)
    {
        if (!IsSupported(type)) return "This resource type does not support this creation flow.";
        if (IsHost(type))
        {
            if (!Uri.TryCreate(Endpoint.Trim(), UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("unix" or "npipe" or "tcp" or "http" or "https" or "ssh"))
                return "Enter an absolute Docker endpoint (unix, npipe, tcp, HTTP, HTTPS, or SSH).";
            if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                return "The Docker endpoint must not contain credentials, query parameters, or a fragment.";
            if ((uri.Scheme is "unix" or "npipe") ? uri.AbsolutePath.Trim('/').Length == 0 : string.IsNullOrWhiteSpace(uri.Host))
                return "Enter the Docker socket path or host address.";
            if (string.IsNullOrWhiteSpace(ServiceHost) || Uri.CheckHostName(ServiceHost.Trim()) == UriHostNameType.Unknown)
                return "Service host is required and must be a hostname or IP address reachable by clients.";
            if (!string.IsNullOrWhiteSpace(PortBindAddress) && !System.Net.IPAddress.TryParse(PortBindAddress.Trim(), out _))
                return "Port bind address must be an IP address.";
            return null;
        }
        if (!resources.Any(resource => resource.Id == RuntimeResourceId && AcceptsDependency(type, resource)))
            return type == "application.sql-database" ? "Select an available SQL Server." : "Select an available container host.";
        if (IsContainer(type))
        {
            if (string.IsNullOrWhiteSpace(Image) || Image.Any(char.IsWhiteSpace) || Image.Contains("://") || Image.Contains('?') || Image.Contains('#'))
                return "Enter a container image reference without a URL scheme, whitespace, or credentials.";
            if (Replicas < 1) return "At least one replica is required.";
        }
        if (type is "application.sql-server" or "application.rabbitmq" && string.IsNullOrWhiteSpace(Version))
            return "Version is required.";
        if (type == "application.sql-server" && Edition is not ("Developer" or "Express" or "Standard" or "Enterprise" or "Evaluation"))
            return "Choose the SQL Server edition appropriate for this environment and license.";
        if (type == "application.sql-database" && string.IsNullOrWhiteSpace(DatabaseName)) return "Database name is required.";
        return null;
    }

    public ResourceDefinition BuildDefinition(string type, IReadOnlyList<Resource> resources)
    {
        var error = ValidateBasics() ?? ValidateRuntime(type, resources);
        if (error is not null) throw new InvalidOperationException(error);
        var attributes = new Dictionary<ResourceAttributeId, ResourceAttributeValue>();
        var provider = type switch
        {
            "application.sql-server" => SqlServerResourceTypeProvider.ProviderId,
            "application.sql-database" => SqlDatabaseResourceTypeProvider.ProviderId,
            "application.rabbitmq" => RabbitMQResourceTypeProvider.ProviderId,
            "application.container-app" => ContainerApplicationResourceTypeProvider.ProviderId,
            "docker.container" => DockerContainerResourceTypeProvider.ProviderId,
            "docker.host" => DockerHostResourceTypeProvider.ProviderId,
            _ => ContainerHostResourceTypeProvider.ProviderId
        };
        if (IsHost(type))
        {
            attributes["container.host.endpoint"] = Endpoint.Trim();
            attributes["container.host.serviceHost"] = ServiceHost.Trim();
            attributes["container.host.default"] = false;
            if (!string.IsNullOrWhiteSpace(PortBindAddress)) attributes["container.host.portBindAddress"] = PortBindAddress.Trim();
        }
        if (IsContainer(type))
        {
            attributes["container.image"] = Image.Trim();
            attributes["container.replicas"] = Replicas;
        }
        if (type is "application.sql-server" or "application.rabbitmq") attributes["version"] = Version.Trim();
        if (type == "application.sql-server") attributes["edition"] = Edition;
        if (type == "application.rabbitmq")
        {
            attributes["rabbitmq.managementUi"] = ManagementUi;
            attributes["user.managed"] = true;
        }
        if (type == "application.sql-database")
        {
            attributes["database.name"] = DatabaseName.Trim();
            attributes["database.ensureCreated"] = false;
        }
        var runtime = resources.FirstOrDefault(resource => resource.Id == RuntimeResourceId);
        return new ResourceDefinition(Name.Trim(), type,
            ResourceNameNormalizer.Normalize(Name, type), provider, Name.Trim(),
            DependsOn: IsHost(type) ? null : [ResourceReference.DependsOnResourceId(runtime!.Id, runtime.EffectiveTypeId)],
            Attributes: new ResourceAttributeValueMap(attributes), Tags: Tags);
    }
}
