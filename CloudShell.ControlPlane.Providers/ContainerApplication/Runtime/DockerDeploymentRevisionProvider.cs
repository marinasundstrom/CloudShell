using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.ResourceModel;
using GraphResource = CloudShell.ResourceModel.Resource;

namespace CloudShell.ControlPlane.Providers;

internal sealed class DockerDeploymentRevisionProvider(
    ResourceModelGraphResourceResolver resolver,
    ILocalDockerContainerApplicationRuntimeBridge runtime) : IResourceDeploymentRevisionProvider
{
    public async Task<ResourceDeploymentRevision?> ObserveAsync(string resourceId, CancellationToken cancellationToken)
    {
        var resource = (await resolver.ResolveAsync(resourceId, cancellationToken: cancellationToken)).Target;
        if (resource is null || resource.Type.TypeId != ContainerApplicationResourceTypeProvider.ResourceTypeId ||
            resource.Attributes.GetString(ContainerApplicationResourceTypeProvider.Attributes.ContainerImage) is not { } image ||
            !SafeReference(image)) return null;

        var desired = new ResourceDeploymentRevision(resourceId, image, null, null,
            LocalDockerContainerApplicationRuntimeConventions.ResolveRuntimeRevisionId(resource));
        try
        {
            return await runtime.ObserveRevisionAsync(resource, desired, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Host availability and unreadable route files cannot establish a serving revision.
            return desired;
        }
    }

    internal static bool SafeReference(string image) =>
        image.Length is > 0 and <= 512 && image.All(c => char.IsAsciiLetterOrDigit(c) || ".-_/:@".Contains(c)) &&
        (!image.Contains('@') || (image.IndexOf('@') == image.IndexOf("@sha256:", StringComparison.Ordinal) &&
            image.Length - image.IndexOf('@') == 72 && image[^64..].All(char.IsAsciiHexDigit)));
}

public sealed partial class LocalDockerContainerApplicationRuntimeBridge
{
    public async Task<ResourceDeploymentRevision> ObserveRevisionAsync(
        GraphResource resource, ResourceDeploymentRevision desired, CancellationToken cancellationToken)
    {
        if (!TryResolveDefinition(resource, out var candidate) ||
            GetConnectivity(resource) != ContainerHostConnectivity.Local ||
            GetDemandReplicaCount(resource) is not null ||
            !TryResolveHttpEndpoint(resource, [], out var endpoint)) return desired;

        var definition = await ResolveContainerNamesAsync(resource, candidate, cancellationToken);
        var count = ResolveReplicas(resource);
        var route = definition.ActiveRoute;
        if (count > ushort.MaxValue || (count > 1 && route is null)) return desired;
        var checks = DockerIngressReadiness.SelectChecks(resource.Capabilities
            .Get<ResourceHealthCheckDefinitionSet>(ResourceHealthCheckCapabilityIds.HealthChecks)?.Checks ?? [], endpoint.Name);
        if (checks.Count == 0) return desired;

        // Inspect only the active set. A staged candidate can be running but receive no traffic.
        const string format = """{{.State.Running}}|{{index .Config.Labels "OWNER"}}|{{.Config.Image}}|{{index .Config.Labels "REVISION"}}|{{range .NetworkSettings.Ports}}{{range .}}{{.HostPort}},{{end}}{{end}}""";
        var names = Enumerable.Range(1, count).Select(i =>
            LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, i));
        var result = await commandRunner.ForResource(resource.EffectiveResourceId).RunAsync("docker",
            ["container", "inspect", "--format", format.Replace("OWNER", ContainerHostRuntimeLabels.OwnerResourceId)
                .Replace("REVISION", RuntimeRevisionLabel), .. names],
            cancellationToken, throwOnError: false, timeout: definition.StatusProbeTimeout ?? _statusProbeTimeout);
        if (result.ExitCode != 0) return desired;
        var rows = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (rows.Length != count) return desired;
        string? serving = null;
        string? servingId = null;
        foreach (var row in rows)
        {
            var fields = row.Split('|');
            if (fields.Length != 5 || fields[0] != "true" || fields[1] != resource.EffectiveResourceId ||
                !DockerDeploymentRevisionProvider.SafeReference(fields[2]) ||
                (route is not null && fields[3] != route.Revision) ||
                (route is null && !fields[4].Split(',').Contains(endpoint.Port!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))) ||
                (serving is not null && serving != fields[2])) return desired;
            serving = fields[2];
            if (fields[3].Length == 20 && fields[3].StartsWith("rev-img-", StringComparison.Ordinal) &&
                fields[3][8..].All(char.IsAsciiHexDigit)) servingId = fields[3];
        }

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false });
        try
        {
            var target = new UriBuilder("http", "127.0.0.1", endpoint.Port!.Value).Uri;
            await DockerIngressReadiness.WaitAsync(client, target, checks, TimeSpan.FromSeconds(3), cancellationToken, route?.Marker);
        }
        catch (TimeoutException)
        {
            return desired with { Ready = false };
        }
        return desired with { ServingRevision = serving, ServingRevisionId = servingId, Ready = true };
    }
}
