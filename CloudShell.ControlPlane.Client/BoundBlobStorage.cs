using CloudShell.Abstractions.Authorization;
using System.Text.RegularExpressions;

namespace CloudShell.ControlPlane.Client;

public sealed partial class BoundControlPlaneEnvironment
{
    private readonly HttpMessageHandler transport;

    internal HttpClient? ConnectBlobStorage(string resourceId, string endpoint, string permission)
    {
        var address = Environment.BaseAddress;
        if (Ended.IsCancellationRequested || address.Scheme != Uri.UriSchemeHttps ||
            endpoint.TrimEnd('/') != address.AbsoluteUri.TrimEnd('/') ||
            !Regex.IsMatch(resourceId, @"\Acloudshell\.blob-container:[a-z0-9][a-z0-9-]{0,62}\z") ||
            permission is not (BlobContainerResourceOperationPermissions.Read or
                BlobContainerResourceOperationPermissions.Write or BlobContainerResourceOperationPermissions.Delete))
            return null;

        var container = resourceId[(resourceId.IndexOf(':') + 1)..];
        var path = new Uri(address, $"api/storage/v1/containers/{container}/blobs");
        return new HttpClient(new BlobTransport(transport, path, permission, Ended)) { BaseAddress = address };
    }

    // Borrow the bundle's destination boundary and credential handler. Only the bundle owns them.
    private sealed class BlobTransport(HttpMessageHandler transport, Uri list, string permission,
        CancellationToken ended) : HttpMessageHandler
    {
        private readonly HttpMessageInvoker invoker = new(transport, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri?.GetLeftPart(UriPartial.Path);
            var expected = list.AbsoluteUri;
            var content = path == expected + "/content";
            var allowed = permission switch
            {
                BlobContainerResourceOperationPermissions.Read =>
                    request.Method == HttpMethod.Get && (path == expected || content) ||
                    request.Method == HttpMethod.Head && content,
                BlobContainerResourceOperationPermissions.Write => request.Method == HttpMethod.Put && content,
                BlobContainerResourceOperationPermissions.Delete => request.Method == HttpMethod.Delete && content,
                _ => false
            };
            if (!allowed || request.Headers.Host is not null)
                throw new UnauthorizedAccessException("Outside the bound blob operation.");

            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, ended);
            lifetime.Token.ThrowIfCancellationRequested();
            return await invoker.SendAsync(request, lifetime.Token);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) invoker.Dispose();
            base.Dispose(disposing);
        }
    }
}
