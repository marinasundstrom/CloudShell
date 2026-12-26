using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.BlobStorageService;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ResourceModel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CloudShell.ControlPlane.Hosting;

public static class ManagedBlobIdentityExtensions
{
    public static TBuilder WithManagedBlobIdentity<TBuilder>(this TBuilder workload)
        where TBuilder : IResourceDefinitionBuilder =>
        workload.WithIdentity(BuiltInResourceIdentityRegistry.ManagedProviderId).ProvisionIdentityOnStartup();
}

internal sealed class ManagedBlobStorage(string endpoint, bool evaluateClaims)
{
    internal static void Configure(WebApplicationBuilder builder, CloudShellAuthenticationOptions authentication)
    {
        var config = builder.Configuration.GetSection("CloudShell:BlobStorage");
        if (config["ManagedEndpoint"] is not { } address) return;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
            !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback) ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !(authentication.BuiltInAuthority.Enabled || authentication.ServiceBearer.Enabled))
            throw new InvalidOperationException("Managed Blob Storage requires a trusted HTTPS or loopback Control Plane URL and bearer authentication.");

        if (authentication.ServiceBearer is { Enabled: true } bearer &&
            (string.IsNullOrWhiteSpace(bearer.Issuer) || string.IsNullOrWhiteSpace(bearer.Audience)))
            throw new InvalidOperationException("Managed Blob Storage requires a service bearer issuer and audience.");

        builder.Services.AddSingleton(new ManagedBlobStorage(address.TrimEnd('/'),
            authentication.Enabled || authentication.EvaluateClaimsWhenDisabled));
        var storage = CloudShellDataDirectory.Storage(builder.Configuration);
        var directory = storage?.GetStateDirectory("blobs") ??
            Path.Combine(CloudShellDataDirectory.ResolvePath(config["Directory"] ?? "Data/managed-blobs",
                builder.Configuration, builder.Environment), "local");
        builder.Services.AddLocalBlobStorage(directory, storage?.GetFileDirectory("blob-objects"));
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
    }

    internal void Map(IEndpointRouteBuilder endpoints)
    {
        var storage = endpoints.ServiceProvider.GetService<ResourceStorage>();
        endpoints.MapBlobStorage(AuthorizeAsync, storage is null ? null : ValidateStore);

        void ValidateStore()
        {
            try
            {
                storage!.ValidateStateFiles("blobs", "blobs.db", "blobs.db-wal", "blobs.db-shm", "blobs.db-journal");
                if (storage.FindFileDirectory("blob-objects") is null) throw new IOException("Missing object directory.");
            }
            catch (InvalidOperationException)
            {
                throw new IOException("The assigned object store is unavailable.");
            }
        }
    }

    private async ValueTask<bool> AuthorizeAsync(HttpContext http, string container, string permission)
    {
        // A cookie, including one accompanying an invalid bearer, cannot authorize a transfer.
        if (!ReferenceEquals(http.User, http.Items[BuiltInAuthorityEndpointExtensions.ValidatedBearer])) return false;
        var services = http.RequestServices;
        const string type = "cloudshell.blob-container";
        var id = $"{type}:{container}";
        var graph = await services.GetRequiredService<ResourceGraphModel>().GetSnapshotAsync(http.RequestAborted);
        if (!graph.Resources.Any(r => r.TypeId == type && r.Name == container && r.EffectiveResourceId == id &&
            r.ResourceAttributes.GetValueOrDefault("endpoint")?.TrimEnd('/') == endpoint)) return false;

        // Workloads need a data grant, without also needing inventory read access.
        var store = services.GetRequiredService<IResourceRegistrationStore>();
        var inventory = store is AuthorizedResourceRegistrationStore secured
            ? secured.GetAuthorizationInventory() : store.GetRegistrations();
        var registration = inventory.FirstOrDefault(r => r.ResourceId == id);
        if (registration is null) return false;
        return evaluateClaims
            ? services.GetRequiredService<ICloudShellAuthorizationService>()
                .CanAccessResource(id, registration.ResourceGroupId, permission)
            : ResourcePermissionClaimAuthorization.HasResourcePermission(http.User, id, permission);
    }
}
