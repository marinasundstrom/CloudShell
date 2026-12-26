using System.Net.Http.Json;
using System.Text.Json.Serialization;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using SourceResource = CloudShell.Abstractions.ResourceManager.Resource;

namespace CloudShell.ControlPlane.Providers;

public sealed class RabbitMQScalingDemandProvider(
    IHttpClientFactory clients, IConfiguration configuration, IOptions<RabbitMQManagementAccessOptions> options,
    IRabbitMQBootstrapCredentialProvider credentials, ResourceGraphModel? graph = null,
    ResourceGraphResolver? resolver = null) : IResourceScalingDemandProvider
{
    public bool CanRead(SourceResource source) =>
        source.EffectiveTypeId == RabbitMQResourceTypeProvider.ResourceTypeId.ToString();

    public async Task<ResourceScalingDemand?> ReadAsync(SourceResource source, string selector, CancellationToken cancellationToken)
    {
        if (!RabbitMQManagementApiHttp.TryGetResourceManagerManagementUri(source, out var address)) return null;
        var login = await RabbitMQResourceConfiguration.ResolveManagementCredentialsAsync(
            source, configuration, options.Value, credentials, graph, resolver, cancellationToken);
        var vhost = RabbitMQResourceConfiguration.ResolveVirtualHost(source, options.Value);
        using var client = clients.CreateClient(RabbitMQManagementApiAccessReconciler.HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            new Uri(address, $"api/queues/{Uri.EscapeDataString(vhost)}/{Uri.EscapeDataString(selector)}"));
        request.Headers.Authorization = RabbitMQManagementApiHttp.CreateAuthorizationHeader(login);
        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) return null;
        var queue = await response.Content.ReadFromJsonAsync<QueueDepth>(cancellationToken);
        return queue is { Ready: >= 0, Processing: >= 0 }
            ? new(queue.Ready.Value, queue.Processing.Value) : null;
    }

    private sealed record QueueDepth(
        [property: JsonPropertyName("messages_ready")] long? Ready,
        [property: JsonPropertyName("messages_unacknowledged")] long? Processing);
}
