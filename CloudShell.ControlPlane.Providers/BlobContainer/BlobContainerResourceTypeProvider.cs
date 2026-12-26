using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.ResourceModel;
using System.Text.RegularExpressions;

namespace CloudShell.ControlPlane.Providers;

public sealed class BlobContainerResourceTypeProvider :
    IResourceTypeProvider, IResourceChangeApplyProvider, IResourceDefinitionApplyProvider,
    IResourceModelResourceManagerEndpointProjectionProvider
{
    public const string ProviderId = "cloudshell.blob-container";
    public static readonly ResourceTypeId ResourceTypeId = ProviderId;
    public static readonly ResourceAttributeId Endpoint = "endpoint";

    public ResourceTypeId TypeId => ResourceTypeId;
    public ResourceTypeDefinition TypeDefinition { get; } = new(
        ResourceTypeId, StorageResourceTypeProvider.ClassId, DefaultProviderId: ProviderId,
        Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeDefinition>
        {
            [Endpoint] = new(Required: true, ValueType: ResourceAttributeValueType.String,
                Description: "CloudShell Blob Storage service base URL.")
        },
        Capabilities: [new(ResourceCommonCapabilityIds.EndpointSource)]);

    internal static void AddClientVariables(CloudShell.ResourceModel.ResourceState resource, Dictionary<string, string> variables,
        IEnumerable<string> segments)
    {
        if (!resource.ResourceAttributes.TryGetValue(Endpoint, out var address)) return;
        foreach (var segment in segments)
        {
            variables[$"CLOUDSHELL_BLOB_{segment}_ENDPOINT"] = address;
            variables[$"CLOUDSHELL_BLOB_{segment}_CONTAINER"] = resource.Name;
        }
    }

    public bool CanValidate(Resource resource) => resource.Type.TypeId == ResourceTypeId;
    public bool CanPlan(Resource resource) => CanValidate(resource);
    public bool CanApply(ResourceChangeSet changes) => CanValidate(changes.Resource);

    private static IReadOnlyList<ResourceDefinitionDiagnostic> Validate(string name, string id, string? endpoint)
    {
        if (!Regex.IsMatch(name, @"\A[a-z0-9][a-z0-9-]{0,62}\z") || id != $"{ProviderId}:{name}")
            return [ResourceDefinitionDiagnostic.Error("blobContainer.invalidIdentity",
                "Use the canonical container ID and a lowercase container name of 1–63 letters, digits or hyphens starting with a letter or digit.")];
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return [ResourceDefinitionDiagnostic.Error("blobContainer.invalidEndpoint",
                "Use an HTTPS service URL or loopback HTTP without credentials, query or fragment.", Endpoint)];
        return [];
    }

    public ValueTask<ResourceDefinitionValidationResult> ValidateAsync(Resource resource, ResourceProviderContext context,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(ResourceDefinitionValidationResult.FromDiagnostics(
            Validate(resource.Name, resource.EffectiveResourceId, resource.Attributes.GetString(Endpoint))));

    public ValueTask<ResourceChangeApplyResult> ApplyChangesAsync(ResourceChangeSet changes,
        ResourceChangeApplyContext context, CancellationToken cancellationToken = default)
    {
        var state = changes.ProposedState;
        var diagnostics = new List<ResourceDefinitionDiagnostic>(changes.Diagnostics);
        diagnostics.AddRange(Validate(state.Name, state.EffectiveResourceId, state.ResourceAttributes.GetValueOrDefault(Endpoint)));
        return ValueTask.FromResult(diagnostics.Any(d => d.Severity == ResourceDefinitionDiagnosticSeverity.Error)
            ? ResourceChangeApplyResult.Rejected(changes, diagnostics)
            : new ResourceChangeApplyResult(changes, state, diagnostics));
    }

    public ValueTask<ResourceDefinitionApplyPlan> PlanApplyAsync(Resource resource,
        ResourceDefinitionApplyContext context, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new ResourceDefinitionApplyPlan(resource,
            [new(resource.EffectiveResourceId, ResourceTypeId, ResourceDefinitionApplyStepKind.AcceptDefinition,
                "Register existing blob container.", resource.ToDefinition())], []));

    public ResourceModelResourceManagerEndpointProjection? GetEndpointProjection(Resource resource)
    {
        if (!CanValidate(resource)) return null;
        var endpoint = resource.Attributes.GetString(Endpoint);
        if (Validate(resource.Name, resource.EffectiveResourceId, endpoint).Count != 0)
            return ResourceModelResourceManagerEndpointProjection.Empty;
        var uri = new Uri(endpoint!);
        var url = $"{uri.AbsoluteUri.TrimEnd('/')}/api/storage/v1/containers/{resource.Name}/blobs";
        return new(
            Endpoints: [ResourceEndpoint.Contract("blobs", uri.Scheme, ResourceExposureScope.Local, uri.Port)],
            EndpointNetworkMappings: [ResourceEndpointNetworkMapping.ForEndpoint(resource.EffectiveResourceId,
                "blobs", url, ResourceExposureScope.Local, sourceEndpointName: "blobs")]);
    }
}

public sealed class BlobContainerResourceDefinitionBuilder(string name)
    : ResourceDefinitionBuilder<BlobContainerResourceDefinitionBuilder>(name)
{
    protected override ResourceTypeId TypeId => BlobContainerResourceTypeProvider.ResourceTypeId;
    protected override string ProviderId => BlobContainerResourceTypeProvider.ProviderId;

    public BlobContainerResourceDefinitionBuilder WithEndpoint(string endpoint) =>
        SetScalarAttribute(BlobContainerResourceTypeProvider.Endpoint, endpoint);
}

public static class BlobContainerResourceDefinitionBuilderExtensions
{
    public static BlobContainerResourceDefinitionBuilder AddBlobContainer(this ResourceGraphBuilder graph,
        string name, string endpoint)
    {
        var container = new BlobContainerResourceDefinitionBuilder(name).WithEndpoint(endpoint);
        graph.Add(container);
        return container;
    }
}
