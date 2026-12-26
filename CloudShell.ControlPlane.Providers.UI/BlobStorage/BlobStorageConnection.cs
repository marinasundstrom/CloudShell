using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Shell;
using Microsoft.Extensions.DependencyInjection.Extensions;
using CloudShell.ControlPlane.Authentication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace CloudShell.ControlPlane.Providers.UI.BlobStorage;

/// <summary>Returns a caller-owned connection for an authorized operation in the bound environment.</summary>
public interface IBlobStorageConnection
{
    HttpClient? Connect(string resourceId, string endpoint, string permission);
}

public static class BlobStorageConnectionExtensions
{
    public static void AddBlobStorageConnections(this IServiceCollection services)
    {
        services.TryAddScoped<IBlobStorageConnection, LocalBlobStorageConnection>();
        services.TryAddKeyedScoped<IBlobStorageConnection, RoutedBlobStorageConnection>(typeof(ICloudShellEnvironmentBinding));
    }

    private sealed class RoutedBlobStorageConnection(ICloudShellEnvironmentBinding? binding = null) : IBlobStorageConnection
    {
        public HttpClient? Connect(string resourceId, string endpoint, string permission) =>
            (binding as IManagedBlobStorageBinding)?.ConnectBlobStorage(resourceId, endpoint, permission);
    }
}

public sealed class LocalBlobStorageConnection(IConfiguration configuration, IServiceProvider services)
    : IBlobStorageConnection
{
    public HttpClient? Connect(string resourceId, string endpoint, string permission)
    {
        if (!resourceId.StartsWith("cloudshell.blob-container:", StringComparison.Ordinal) ||
            permission is not (BlobContainerResourceOperationPermissions.Read or
                BlobContainerResourceOperationPermissions.Write or BlobContainerResourceOperationPermissions.Delete))
            return null;
        // Never send an authority token to a destination supplied only by a template.
        var trusted = configuration["CloudShell:BlobStorage:Endpoint"]?.TrimEnd('/');
        var audience = configuration["CloudShell:BlobStorage:Audience"];
        if (configuration["CloudShell:BlobStorage:ManagedEndpoint"]?.TrimEnd('/') == endpoint.TrimEnd('/'))
        {
            trusted = endpoint.TrimEnd('/');
            audience = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<CloudShellAuthenticationOptions>>()
                .Value.BuiltInAuthority.Audience;
        }
        if (string.IsNullOrWhiteSpace(audience) || trusted != endpoint.TrimEnd('/') ||
            !Uri.TryCreate(trusted + "/", UriKind.Absolute, out var address) ||
            !(address.Scheme == "https" || address.Scheme == "http" && address.IsLoopback) ||
            address.UserInfo.Length != 0 || address.Query.Length != 0 || address.Fragment.Length != 0 ||
            services.GetService<BuiltInAuthorityTokenService>() is not { } issuer)
            return null;

        var claim = ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue(resourceId, permission);
        var token = issuer.IssueToken([new Claim(CloudShellAuthorizationClaimTypes.ResourcePermission, claim)], audience, []);
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = address
        };
        http.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);
        return http;
    }
}
