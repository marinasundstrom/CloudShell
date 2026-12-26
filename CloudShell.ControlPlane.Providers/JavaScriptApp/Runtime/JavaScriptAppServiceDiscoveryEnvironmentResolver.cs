using IResourceEndpointMappingObservationSource = CloudShell.Abstractions.ResourceManager.IResourceEndpointMappingObservationSource;

namespace CloudShell.ControlPlane.Providers;

public sealed class JavaScriptAppServiceDiscoveryEnvironmentResolver(
    ResourceGraphModel? graphModel = null,
    IContainerHostCommandPlatform? commandPlatform = null,
    IEnumerable<IResourceEndpointMappingObservationSource>? endpointObservations = null) : IJavaScriptAppRuntimeEnvironmentProvider
{
    private readonly ResourceGraphModel? _graphModel = graphModel;

    public async ValueTask<IReadOnlyDictionary<string, string>> ResolveAsync(
        Resource resource,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resource);

        var references = resource.Attributes.GetObject<ResourceReference[]>(
            JavaScriptAppResourceTypeProvider.Attributes.References) ?? [];
        if (_graphModel is null || references.Length == 0)
        {
            var selectedVariables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            EndpointDiscovery.AddVariables(resource, selectedVariables, endpointObservations);
            return selectedVariables;
        }

        var snapshot = await _graphModel.GetSnapshotAsync(cancellationToken);
        var resources = snapshot.Resources.ToDictionary(
            state => state.EffectiveResourceId,
            StringComparer.OrdinalIgnoreCase);
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var reference in references)
        {
            if (!reference.TryGetResourceId(out var resourceId) ||
                !resources.TryGetValue(resourceId, out var dependency))
            {
                continue;
            }

            AddServiceDiscoveryVariables(dependency, variables);
        }

        EndpointDiscovery.AddVariables(resource, variables, endpointObservations);
        return variables;
    }

    private void AddServiceDiscoveryVariables(
        ResourceState resource,
        Dictionary<string, string> variables)
    {
        var connectivity = ContainerHostConnectivity.ForServiceDiscovery(resource, commandPlatform);
        foreach (var endpoint in GetEndpointRequests(resource))
        {
            var address = CreateEndpointAddress(endpoint, connectivity);
            if (address is null)
            {
                continue;
            }

            foreach (var endpointKey in GetEndpointKeys(endpoint))
            {
                foreach (var serviceName in ResolveServiceDiscoveryNames(resource))
                {
                    variables[$"services__{serviceName}__{endpointKey}__0"] = address;
                }
            }
        }

        AddEndpointAttribute(
            resource,
            variables,
            ConfigurationStoreResourceTypeProvider.ResourceTypeId,
            ConfigurationStoreResourceTypeProvider.Attributes.Endpoint,
            "settings");
        if (resource.TypeId == BlobContainerResourceTypeProvider.ResourceTypeId)
        {
            AddEndpointAttribute(resource, variables, resource.TypeId, BlobContainerResourceTypeProvider.Endpoint, "blobs");
            BlobContainerResourceTypeProvider.AddClientVariables(resource, variables, ResolveCloudShellClientEnvironmentSegments(resource));
        }
        AddConfigurationStoreClientVariables(resource, variables);
        AddEndpointAttribute(
            resource,
            variables,
            SecretsVaultResourceTypeProvider.ResourceTypeId,
            SecretsVaultResourceTypeProvider.Attributes.Endpoint,
            "secrets");
        AddSecretsVaultClientVariables(resource, variables);
    }

    private static IReadOnlyList<NetworkingEndpointRequestValue> GetEndpointRequests(
        ResourceState resource)
    {
        if (resource.TypeId == JavaScriptAppResourceTypeProvider.ResourceTypeId)
        {
            return resource.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
                JavaScriptAppResourceTypeProvider.Attributes.EndpointRequests) ?? [];
        }

        if (resource.TypeId == AspNetCoreProjectResourceTypeProvider.ResourceTypeId)
        {
            return resource.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
                AspNetCoreProjectResourceTypeProvider.Attributes.EndpointRequests) ?? [];
        }

        if (resource.TypeId == JavaAppResourceTypeProvider.ResourceTypeId)
        {
            return resource.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
                JavaAppResourceTypeProvider.Attributes.EndpointRequests) ?? [];
        }

        if (resource.TypeId == GoAppResourceTypeProvider.ResourceTypeId)
        {
            return resource.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
                GoAppResourceTypeProvider.Attributes.EndpointRequests) ?? [];
        }

        if (resource.TypeId == PythonAppResourceTypeProvider.ResourceTypeId)
        {
            return resource.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
                PythonAppResourceTypeProvider.Attributes.EndpointRequests) ?? [];
        }

        if (resource.TypeId == ContainerApplicationResourceTypeProvider.ResourceTypeId)
        {
            return resource.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
                ContainerApplicationResourceTypeProvider.Attributes.EndpointRequests) ?? [];
        }

        if (resource.TypeId == SqlServerResourceTypeProvider.ResourceTypeId)
        {
            return resource.ResourceAttributeValues.GetObject<NetworkingEndpointRequestValue[]>(
                SqlServerResourceTypeProvider.Attributes.EndpointRequests) ?? [];
        }

        return [];
    }

    private static void AddEndpointAttribute(
        ResourceState resource,
        Dictionary<string, string> variables,
        ResourceTypeId typeId,
        ResourceAttributeId attributeId,
        string endpointName)
    {
        if (resource.TypeId != typeId ||
            !resource.ResourceAttributeValues.TryGetValue(attributeId, out var value) ||
            !value.TryGetScalarString(out var address) ||
            !Uri.TryCreate(address, UriKind.Absolute, out var endpointUri))
        {
            return;
        }

        foreach (var endpointKey in GetEndpointKeys(endpointName, endpointUri.Scheme))
        {
            foreach (var serviceName in ResolveServiceDiscoveryNames(resource))
            {
                variables[$"services__{serviceName}__{endpointKey}__0"] = address;
            }
        }
    }

    private static void AddConfigurationStoreClientVariables(
        ResourceState resource,
        Dictionary<string, string> variables)
    {
        if (resource.TypeId != ConfigurationStoreResourceTypeProvider.ResourceTypeId ||
            !TryGetAbsoluteEndpoint(
                resource,
                ConfigurationStoreResourceTypeProvider.Attributes.Endpoint,
                out var baseEndpoint))
        {
            return;
        }

        var settingsEndpoint =
            $"{baseEndpoint.ToString().TrimEnd('/')}/api/configuration/stores/{Uri.EscapeDataString(resource.EffectiveResourceId)}/settings";
        variables.TryAdd("CLOUDSHELL_CONFIGURATION_SERVICE_NAME", resource.Name);
        foreach (var segment in ResolveCloudShellClientEnvironmentSegments(resource))
        {
            variables[$"CLOUDSHELL_CONFIGURATION_{segment}_STORE_ID"] =
                resource.EffectiveResourceId;
            variables[$"CLOUDSHELL_CONFIGURATION_{segment}_ENDPOINT"] =
                settingsEndpoint;
        }
    }

    private static void AddSecretsVaultClientVariables(
        ResourceState resource,
        Dictionary<string, string> variables)
    {
        if (resource.TypeId != SecretsVaultResourceTypeProvider.ResourceTypeId ||
            !TryGetAbsoluteEndpoint(
                resource,
                SecretsVaultResourceTypeProvider.Attributes.Endpoint,
                out var baseEndpoint))
        {
            return;
        }

        var secretsEndpoint =
            $"{baseEndpoint.ToString().TrimEnd('/')}/api/secrets/vaults/{Uri.EscapeDataString(resource.EffectiveResourceId)}/secrets";
        variables.TryAdd("CLOUDSHELL_SECRETS_VAULT_NAME", resource.Name);
        foreach (var segment in ResolveCloudShellClientEnvironmentSegments(resource))
        {
            variables[$"CLOUDSHELL_SECRETS_{segment}_VAULT_ID"] =
                resource.EffectiveResourceId;
            variables[$"CLOUDSHELL_SECRETS_{segment}_ENDPOINT"] =
                secretsEndpoint;
        }
    }

    private static bool TryGetAbsoluteEndpoint(
        ResourceState resource,
        ResourceAttributeId attributeId,
        out Uri endpoint)
    {
        endpoint = null!;
        if (resource.ResourceAttributeValues.TryGetValue(attributeId, out var value) &&
            value.TryGetScalarString(out var address) &&
            Uri.TryCreate(address, UriKind.Absolute, out var parsedEndpoint))
        {
            endpoint = parsedEndpoint;
            return true;
        }

        return false;
    }

    private static IReadOnlyList<string> ResolveServiceDiscoveryNames(ResourceState resource)
    {
        var configured = resource.ResourceAttributeValues.TryGetValue(
            ResolveServiceDiscoveryAttribute(resource.TypeId),
            out var value) &&
            value.TryGetScalarString(out var serviceDiscoveryName)
                ? serviceDiscoveryName
                : null;

        return new[]
            {
                configured,
                resource.Name,
                resource.EffectiveResourceId
            }
            .Select(CreateConfigurationSegment)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Cast<string>()
            .ToArray();
    }

    private static ResourceAttributeId ResolveServiceDiscoveryAttribute(
        ResourceTypeId typeId)
    {
        if (typeId == AspNetCoreProjectResourceTypeProvider.ResourceTypeId)
        {
            return AspNetCoreProjectResourceTypeProvider.Attributes.ServiceDiscoveryName;
        }

        if (typeId == JavaAppResourceTypeProvider.ResourceTypeId)
        {
            return JavaAppResourceTypeProvider.Attributes.ServiceDiscoveryName;
        }

        if (typeId == GoAppResourceTypeProvider.ResourceTypeId)
        {
            return GoAppResourceTypeProvider.Attributes.ServiceDiscoveryName;
        }

        if (typeId == PythonAppResourceTypeProvider.ResourceTypeId)
        {
            return PythonAppResourceTypeProvider.Attributes.ServiceDiscoveryName;
        }

        return JavaScriptAppResourceTypeProvider.Attributes.ServiceDiscoveryName;
    }

    private static IReadOnlyList<string> ResolveCloudShellClientEnvironmentSegments(
        ResourceState resource) =>
        new[]
            {
                resource.Name,
                resource.EffectiveResourceId
            }
            .Select(CreateEnvironmentSegment)
            .Where(segment => !string.IsNullOrWhiteSpace(segment))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Cast<string>()
            .ToArray();

    private static IReadOnlyList<string> GetEndpointKeys(NetworkingEndpointRequestValue endpoint)
    {
        var keys = new List<string>();
        AddIfValid(keys, endpoint.Name);
        AddIfValid(keys, endpoint.Protocol);
        return keys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static IReadOnlyList<string> GetEndpointKeys(
        string endpointName,
        string protocol)
    {
        var keys = new List<string>();
        AddIfValid(keys, endpointName);
        AddIfValid(keys, protocol);
        return keys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string? CreateEndpointAddress(
        NetworkingEndpointRequestValue endpoint,
        ContainerHostConnectivity connectivity)
    {
        if (endpoint.Port is not > 0 ||
            string.IsNullOrWhiteSpace(endpoint.Protocol))
        {
            return null;
        }

        var host = connectivity.ResolveServiceHost(FirstNonEmpty(endpoint.Host, endpoint.IpAddress, "localhost"));
        host = ContainerHostConnectivity.FormatHost(host);
        var protocol = endpoint.Protocol.Trim().ToLowerInvariant();
        return protocol is "http" or "https"
            ? $"{protocol}://{host}:{endpoint.Port.Value}"
            : $"{host}:{endpoint.Port.Value}";
    }

    private static void AddIfValid(List<string> values, string? value)
    {
        var segment = CreateConfigurationSegment(value);
        if (!string.IsNullOrWhiteSpace(segment))
        {
            values.Add(segment);
        }
    }

    private static string? CreateConfigurationSegment(string? value)
    {
        var segment = CreateEnvironmentSegment(value);
        return string.IsNullOrWhiteSpace(segment)
            ? null
            : segment.ToLowerInvariant();
    }

    private static string? CreateEnvironmentSegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var chars = value
            .Trim()
            .Select(character => char.IsLetterOrDigit(character)
                ? char.ToUpperInvariant(character)
                : '_')
            .ToArray();
        var segment = new string(chars).Trim('_');
        while (segment.Contains("__", StringComparison.Ordinal))
        {
            segment = segment.Replace("__", "_", StringComparison.Ordinal);
        }

        return string.IsNullOrWhiteSpace(segment) ? null : segment;
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }
}
