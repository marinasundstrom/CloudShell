using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;

namespace CloudShell.ResourceHost;

public sealed class SampleResourceProvider : IResourceProvider, IResourceProcedureProvider
{
    private readonly bool designPreview;
    private readonly int startupDelayMilliseconds;
    private readonly Dictionary<string, CancellationTokenSource> startups = new(StringComparer.OrdinalIgnoreCase);
    public SampleResourceProvider(IConfiguration configuration)
    {
        designPreview = configuration.GetValue<bool>("DesignPreview:Enabled");
        startupDelayMilliseconds = Math.Clamp(configuration.GetValue<int>("DesignPreview:StartupDelayMilliseconds"), 0, 120000);
    }

    public const string ProviderId = "sample.resources";

    private readonly object gate = new();
    private readonly HashSet<string> deleted = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ResourceState> states = new(StringComparer.OrdinalIgnoreCase)
    {
        ["sample:api"] = ResourceState.Running,
        ["sample:database"] = ResourceState.Running,
        ["sample:worker"] = ResourceState.Stopped
    };

    public string Id => ProviderId;

    public string DisplayName => "Sample Resources";

    public IReadOnlyList<Resource> GetResources()
    {
        Resource[] resources =
        [
            Create(
                "sample:api",
                "Sample API",
                ResourceState.Running,
                "https://api.sample.local",
                dependsOn: ["sample:database"]),
            Create(
                "sample:database",
                "Sample Database",
                ResourceState.Running,
                "tcp://sample-db:5432"),
            Create(
                "sample:worker",
                "Sample Worker",
                ResourceState.Stopped,
                "queue://sample-work")
        ];

        if (designPreview)
        {
            resources = [..resources, ..CreateContainerPreview(),
                Create("sample:devices", "Device Registry (simulated)", ResourceState.Running, "https://devices.example.test", kind: "Device Registry", typeId: DeviceRegistryResourceTypeProvider.ResourceTypeId.ToString()),
                Create("sample:sql", "SQL Server (simulated)", ResourceState.Running, "tcp://sql.example.test:1433", kind: "SQL server", typeId: SqlServerResourceTypeProvider.ResourceTypeId.ToString()),
                Create("sample:orders-db", "Orders", ResourceState.Running, "sql://sql.example.test/orders", kind: "Database", typeId: SqlDatabaseResourceTypeProvider.ResourceTypeId.ToString(), parentId: "sample:sql"),
                Create("sample:reporting-db", "Reporting", ResourceState.Stopped, "sql://sql.example.test/reporting", kind: "Database", typeId: SqlDatabaseResourceTypeProvider.ResourceTypeId.ToString(), parentId: "sample:sql"),
                Create("sample:archive-db", "HistoricalOrdersArchiveForInternationalFulfillmentAndReturns", ResourceState.Running, "sql://sql.example.test/archive", kind: "Database", typeId: SqlDatabaseResourceTypeProvider.ResourceTypeId.ToString(), parentId: "sample:sql"),
                Create("sample:analytics-db", "Analytics", ResourceState.Degraded, "sql://sql.example.test/analytics", kind: "Database", typeId: SqlDatabaseResourceTypeProvider.ResourceTypeId.ToString(), parentId: "sample:sql"),
                Create("sample:audit-db", "Audit", ResourceState.Running, "sql://sql.example.test/audit", kind: "Database", typeId: SqlDatabaseResourceTypeProvider.ResourceTypeId.ToString(), parentId: "sample:sql"),
                Create("sample:warehouse-db", "Warehouse", ResourceState.Running, "sql://sql.example.test/warehouse", kind: "Database", typeId: SqlDatabaseResourceTypeProvider.ResourceTypeId.ToString(), parentId: "sample:sql"),
                Create("sample:unknown-db", "Unreported", ResourceState.Unknown, "sql://sql.example.test/unknown", kind: "Database", typeId: SqlDatabaseResourceTypeProvider.ResourceTypeId.ToString(), parentId: "sample:sql"),
                Create("sample:broker", "RabbitMQ (simulated)", ResourceState.Running, "amqp://broker.example.test:5672", kind: "Message broker", typeId: RabbitMQResourceTypeProvider.ResourceTypeId.ToString(), endpointName: "amqp") with
                {
                    Attributes = new Dictionary<string, string>
                    {
                        [EnvironmentVariablesCapabilityProvider.AttributeId.ToString()] = """
                        {
                          "REGION": "Europe",
                          "ARCHIVE_PATH": "/var/lib/cloudshell/manufacturing/international-fulfillment/archive/2026/december",
                          "APPLICATION_LABEL": "International fulfillment and returns message broker"
                        }
                        """
                    }
                },
                Create("sample:orders-queue", "Orders awaiting fulfillment", ResourceState.Running, "queue://orders", kind: "Queue", typeId: "sample-queue", parentId: "sample:broker"),
                Create("sample:deadletters", "Orders awaiting fulfillment / dead letters", ResourceState.Stopped, "queue://orders-deadletters", kind: "Queue", typeId: "sample-queue", parentId: "sample:orders-queue")];
        }
        if (designPreview)
            resources = resources.Select(resource => resource.Id is "sample:api" or "sample:worker" or "sample:database"
                ? resource with { HealthChecks = DesignPreviewHealthEvaluator.Checks } : resource).ToArray();
        return resources.Where(resource => !IsDeleted(resource.Id)).ToArray();
    }

    public Task<ResourceProcedureResult> DeleteAsync(
        ResourceProcedureContext context,
        CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            states.Remove(context.Resource.Id);
            deleted.Add(context.Resource.Id);
        }

        return Task.FromResult(ResourceProcedureResult.Completed($"Deleted {context.Resource.Name}."));
    }

    public async Task<ResourceProcedureResult> ExecuteActionAsync(
        ResourceProcedureContext context,
        ResourceAction action,
        CancellationToken cancellationToken = default)
    {
        if (startupDelayMilliseconds > 0 && action.Kind is ResourceActionKind.Start or ResourceActionKind.Restart)
        {
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            lock (gate)
            {
                if (startups.ContainsKey(context.Resource.Id))
                    throw new InvalidOperationException("Startup is already in progress.");
                startups[context.Resource.Id] = startup;
                states[context.Resource.Id] = ResourceState.Starting;
            }
            try
            {
                await Task.Delay(startupDelayMilliseconds, startup.Token);
                lock (gate)
                {
                    startup.Token.ThrowIfCancellationRequested();
                    states[context.Resource.Id] = ResourceState.Running;
                }
                return ResourceProcedureResult.Completed($"{action.DisplayName} completed for {context.Resource.Name}.");
            }
            catch (OperationCanceledException)
            {
                lock (gate) { states[context.Resource.Id] = ResourceState.Stopped; }
                throw;
            }
            finally
            {
                lock (gate) { startups.Remove(context.Resource.Id); }
            }
        }

        var state = action.Kind switch
        {
            ResourceActionKind.Start or ResourceActionKind.Restart => ResourceState.Running,
            ResourceActionKind.Stop => ResourceState.Stopped,
            ResourceActionKind.Pause => ResourceState.Paused,
            _ => context.Resource.State ?? ResourceState.Unknown
        };

        lock (gate)
        {
            if (action.Kind == ResourceActionKind.Stop && startups.TryGetValue(context.Resource.Id, out var startup))
                startup.Cancel();
            states[context.Resource.Id] = state;
            deleted.Remove(context.Resource.Id);
        }

        return ResourceProcedureResult.Completed($"{action.DisplayName} completed for {context.Resource.Name}.");
    }

    private IEnumerable<Resource> CreateContainerPreview()
    {
        const string appId = "sample:container-app";
        const string image = "registry.example.test/manufacturing/europe/international-fulfillment-api:2026.12.03-release-candidate";
        const string revision = "international-fulfillment-production-20261203-001";
        yield return Create(appId, "Fulfillment API (simulated)", ResourceState.Running,
            "https://fulfillment.example.test", dependsOn: ["sample:archive-volume"], kind: "Container app", typeId: "application.container-app") with
        {
            Attributes = new Dictionary<string, string>
            {
                [ResourceAttributeNames.ContainerImage] = image,
                [ResourceAttributeNames.ContainerReplicasEnabled] = "true",
                [ResourceAttributeNames.ContainerReplicas] = "3",
                [ResourceAttributeNames.DeploymentRevision] = revision
            }
        };
        yield return Create("sample:archive-volume", "International fulfillment archive volume (simulated)",
            ResourceState.Running, "file:///preview/archive", kind: "Volume",
            typeId: CloudShellVolumeResourceTypeProvider.ResourceTypeId.ToString()) with
        {
            Actions = [],
            Endpoints = [],
            EndpointNetworkMappings = []
        };
        for (var ordinal = 1; ordinal <= 3; ordinal++)
        {
            yield return Create($"sample:container-replica-{ordinal}", $"Fulfillment API / replica {ordinal}",
                ResourceState.Running, $"http://replica-{ordinal}.example.test:8080", kind: "Container replica",
                typeId: "runtime.container", parentId: appId) with
            {
                Capabilities = [new(ResourceCapabilityIds.Monitoring)],
                Attributes = new Dictionary<string, string>
                {
                    [ResourceAttributeNames.RuntimeKind] = "containerReplica",
                    [ResourceAttributeNames.RuntimeMaterialization] = "orchestratorMaterialized",
                    [ResourceAttributeNames.RuntimeReplicaOrdinal] = ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    [ResourceAttributeNames.RuntimeReplicaCount] = "3",
                    [ResourceAttributeNames.RuntimeRevision] = revision,
                    [ResourceAttributeNames.ContainerImage] = image,
                    [ResourceAttributeNames.RuntimeContainerName] = $"cloudshell-development-fulfillment-api-replica-{ordinal}-preview",
                    [ResourceAttributeNames.ContainerHostId] = "shared-development-container-host-europe"
                }
            };
        }
    }

    private Resource Create(
        string id,
        string name,
        ResourceState state,
        string endpoint,
        IReadOnlyList<string>? dependsOn = null,
        string kind = "Sample service", string typeId = "sample-service", string? parentId = null, string endpointName = "default")
    {
        lock (gate)
        {
            state = states.TryGetValue(id, out var currentState) ? currentState : state;
        }

        return new(
            id,
            name,
            kind,
            DisplayName,
            "local",
            state,
            [ResourceEndpoint.Contract(endpointName, GetProtocol(endpoint), ResourceExposureScope.Public, GetPort(endpoint))],
            "0.1.0",
            DateTimeOffset.UtcNow,
            dependsOn ?? [],
            TypeId: typeId,
            ParentResourceId: parentId,
            Actions: CreateActions(state),
            EndpointNetworkMappings:
            [
                ResourceEndpointNetworkMapping.ForEndpoint(
                    id,
                    endpointName,
                    endpoint,
                    ResourceExposureScope.Public,
                    sourceEndpointName: endpointName)
            ]);
    }

    private static string GetProtocol(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            ? uri.Scheme
            : endpoint.Split(':', 2)[0];

    private static int? GetPort(string endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) && uri.Port > 0
            ? uri.Port
            : null;

    private static IReadOnlyList<ResourceAction> CreateActions(ResourceState state) =>
        state switch
        {
            ResourceState.Running => [ResourceAction.Stop, ResourceAction.Restart],
            ResourceState.Starting => [ResourceAction.Stop with { DisplayName = "Abort startup", Description = "Cancel the simulated startup." }],
            _ => [ResourceAction.Start]
        };

    private bool IsDeleted(string id)
    {
        lock (gate)
        {
            return deleted.Contains(id);
        }
    }
}
