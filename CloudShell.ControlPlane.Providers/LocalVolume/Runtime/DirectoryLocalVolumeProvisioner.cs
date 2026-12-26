using CloudShell.Abstractions.Hosting;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudShell.ControlPlane.Providers;

/// <summary>Materializes local volumes under an administrator-owned, persistent directory.</summary>
public sealed class DirectoryLocalVolumeProvisioner : ILocalVolumeProvisioner
{
    private readonly string rootDirectory;

    public DirectoryLocalVolumeProvisioner(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        if (!Path.IsPathFullyQualified(rootDirectory))
        {
            throw new ArgumentException("The volume root must be an absolute host path.", nameof(rootDirectory));
        }

        this.rootDirectory = Path.GetFullPath(rootDirectory);
    }

    /// <summary>Resolves a stable host-side path. This does not create or mount the volume.</summary>
    public string GetVolumeDirectory(Resource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        if (resource.Type.TypeId != LocalVolumeResourceTypeProvider.ResourceTypeId)
        {
            throw new ArgumentException("A local volume resource is required.", nameof(resource));
        }

        // Resource names and IDs are never interpreted as filesystem paths.
        var key = Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes(resource.EffectiveResourceId.ToUpperInvariant())));
        return Path.Combine(rootDirectory, key);
    }

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ProvisionAsync(
        Resource resource,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var directory = GetVolumeDirectory(resource);
        try
        {
            // The root and its ancestors are administrator-controlled. A volume must
            // never redirect provisioning through a symlink or junction below it.
            if (new DirectoryInfo(directory).LinkTarget is not null)
            {
                return Failure(resource, "storage.volume.pathRedirected",
                    "The local volume directory is a symbolic link or junction. Provisioning was refused.");
            }

            Directory.CreateDirectory(directory);
            return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
            [
                new(ResourceDefinitionDiagnosticSeverity.Information,
                    "storage.volume.provisioned", "Local volume directory is provisioned. Existing data was retained.",
                    resource.EffectiveResourceId)
            ]);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failure(resource, "storage.volume.provisionFailed",
                "The local volume directory could not be provisioned. Check the host storage root and filesystem permissions.");
        }
    }

    private static ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> Failure(
        Resource resource, string code, string message) =>
        ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
            [ResourceDefinitionDiagnostic.Error(code, message, resource.EffectiveResourceId)]);
}

public static class DirectoryLocalVolumeServiceCollectionExtensions
{
    /// <summary>Explicitly enables filesystem provisioning on the executing Control Plane host.</summary>
    public static IServiceCollection AddDirectoryLocalVolumeProvisioner(
        this IServiceCollection services, string rootDirectory)
    {
        ArgumentNullException.ThrowIfNull(services);
        var provisioner = new DirectoryLocalVolumeProvisioner(rootDirectory);
        services.AddLocalVolumeResourceType();
        services.Replace(ServiceDescriptor.Singleton<DirectoryLocalVolumeProvisioner>(sp =>
            sp.GetService<IResourceStorage>() is { } storage
                ? new DirectoryLocalVolumeProvisioner(storage.GetFileDirectory("local-volumes"))
                : provisioner));
        services.Replace(ServiceDescriptor.Singleton<ILocalVolumeProvisioner>(sp =>
            sp.GetRequiredService<DirectoryLocalVolumeProvisioner>()));
        return services;
    }
}
