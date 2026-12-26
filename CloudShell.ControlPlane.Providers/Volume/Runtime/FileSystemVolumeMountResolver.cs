using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.Providers;

public sealed record ResolvedFileSystemVolumeMount(string VolumeId, string SourcePath, string TargetPath, bool ReadOnly)
{
    public string DockerMountArgument => $"type=bind,source={SourcePath},target={TargetPath}" + (ReadOnly ? ",readonly" : "");
}

/// <summary>Host-local attachment adapter. Remote/shared storage needs its own runtime adapter.</summary>
public interface IFileSystemVolumeMountResolver
{
    ValueTask<IReadOnlyList<ResolvedFileSystemVolumeMount>> ResolveAsync(Resource resource, CancellationToken cancellationToken = default);
}

public sealed class FileSystemVolumeMountResolver(
    IServiceScopeFactory scopeFactory,
    IHostEnvironment? hostEnvironment = null,
    DirectoryLocalVolumeProvisioner? localVolumes = null,
    IContainerHostCommandPlatform? commandPlatform = null) : IFileSystemVolumeMountResolver
{
    public async ValueTask<IReadOnlyList<ResolvedFileSystemVolumeMount>> ResolveAsync(Resource resource, CancellationToken cancellationToken = default)
    {
        var mounts = GetMounts(resource);
        if (mounts.Count == 0) return [];
        EnsureLocalContainerHost(resource, commandPlatform);
        using var scope = scopeFactory.CreateScope();
        var snapshot = await scope.ServiceProvider.GetRequiredService<ResourceGraphModel>().GetSnapshotAsync(cancellationToken);
        var graph = scope.ServiceProvider.GetRequiredService<ResourceGraphResolver>()
            .ResolveResourceAndDependencies(snapshot, resource.EffectiveResourceId);
        if (graph.HasErrors) throw new InvalidOperationException("Volume dependencies could not be resolved. Check the resource graph.");
        var resolved = new List<ResolvedFileSystemVolumeMount>();
        var targets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mount in mounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(mount.TargetPath) || !mount.TargetPath.StartsWith('/') ||
                mount.TargetPath == "/" || mount.TargetPath.Split('/').Contains("..") || !targets.Add(mount.TargetPath.TrimEnd('/')))
                throw new InvalidOperationException("Volume mounts require distinct absolute container target paths other than root, without parent traversal.");
            ValidateMountField(mount.TargetPath);
            var volume = graph.Resources.FirstOrDefault(candidate => string.Equals(candidate.EffectiveResourceId, mount.Volume, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("A mounted volume could not be resolved.");
            if (string.Equals(volume.Attributes.GetString(CloudShellVolumeResourceTypeProvider.Attributes.AccessMode), "ReadOnlyMany", StringComparison.OrdinalIgnoreCase) && !mount.ReadOnly)
                throw new InvalidOperationException("A read-only volume cannot be attached as writable.");
            var source = await ResolveSourceAsync(volume, graph.Resources, hostEnvironment?.ContentRootPath ?? throw new InvalidOperationException("Volume attachment requires a configured execution host content root."), localVolumes, cancellationToken,
                scope.ServiceProvider.GetService<IResourceStorage>());
            ValidateMountField(source);
            resolved.Add(new(mount.Volume, source, mount.TargetPath, mount.ReadOnly));
        }
        return resolved;
    }

    public static IReadOnlyList<VolumeMountDefinition> GetMounts(Resource resource)
    {
        var definition = resource.State.GetCapability<VolumeConsumerDefinition>(VolumeConsumerCapabilityProvider.CapabilityIdValue) ??
            resource.Capabilities.Get<VolumeConsumerDefinition>(VolumeConsumerCapabilityProvider.CapabilityIdValue);
        return definition?.Mounts ?? [];
    }

    public static void EnsureLocalContainerHost(Resource resource, IContainerHostCommandPlatform? commandPlatform)
    {
        var plan = commandPlatform?.CreatePlan(resource.EffectiveResourceId);
        var endpoint = plan?.Host?.Endpoint ?? System.Environment.GetEnvironmentVariable("DOCKER_HOST");
        var remoteEndpoint = Uri.TryCreate(endpoint, UriKind.Absolute, out var address) &&
            address.Scheme is "ssh" or "tcp" or "http" or "https" && !address.IsLoopback;
        if (remoteEndpoint || plan?.Connectivity.ServiceHost is not null)
            throw new InvalidOperationException("Host-local volumes cannot be attached to a remote container host. Use storage provided on that execution host.");
    }

    public static async ValueTask<string> ResolveSourceAsync(Resource volume, IReadOnlyList<Resource> resources,
        string basePath, DirectoryLocalVolumeProvisioner? localVolumes, CancellationToken cancellationToken,
        IResourceStorage? allocation = null)
    {
        if (volume.Type.TypeId == LocalVolumeResourceTypeProvider.ResourceTypeId)
        {
            if (localVolumes is null) throw new InvalidOperationException("Local volume attachment requires a host directory provisioner.");
            var diagnostics = await localVolumes.ProvisionAsync(volume, cancellationToken);
            if (diagnostics.Any(diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error))
                throw new InvalidOperationException("The local volume could not be provisioned for attachment.");
            return localVolumes.GetVolumeDirectory(volume);
        }
        if (volume.Type.TypeId != CloudShellVolumeResourceTypeProvider.ResourceTypeId ||
            !string.Equals(volume.Attributes.GetString(CloudShellVolumeResourceTypeProvider.Attributes.StorageMedium), StorageResourceDefaults.FileSystemMedium, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This runtime requires a filesystem-backed volume.");
        var provider = volume.Attributes.GetString(CloudShellVolumeResourceTypeProvider.Attributes.Provider);
        if (!string.IsNullOrWhiteSpace(provider) && !string.Equals(provider, StorageResourceDefaults.LocalProvider, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(provider, StorageProviderNames.LocalStorage, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This volume requires a provider-specific attachment adapter.");
        var location = volume.Attributes.GetString(CloudShellVolumeResourceTypeProvider.Attributes.Location);
        if (allocation is not null)
        {
            // A declaration cannot select a host path or another resource's directory.
            var subPath = volume.Attributes.GetString(CloudShellVolumeResourceTypeProvider.Attributes.SubPath);
            foreach (var value in new[] { location, subPath })
                if (!string.IsNullOrEmpty(value) && (Path.IsPathRooted(value) || value.Split('/', '\\').Contains("..")))
                    throw new InvalidOperationException("Scoped volume declarations cannot select host paths.");
            return allocation.GetFileDirectory("volumes", volume.EffectiveResourceId.ToUpperInvariant());
        }
        if (!string.IsNullOrWhiteSpace(location)) return ResolvePath(location, null, basePath);
        var storageIds = volume.State.StartupDependencies.Select(reference => reference.TryGetResourceId(out var id) ? id : null).ToArray();
        var storage = resources.Where(candidate => candidate.Type.TypeId == StorageResourceTypeProvider.ResourceTypeId &&
            storageIds.Contains(candidate.EffectiveResourceId, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (storage.Length != 1) throw new InvalidOperationException("A volume must reference exactly one storage root or declare a location.");
        location = storage[0].Attributes.GetString(StorageResourceTypeProvider.Attributes.Location);
        if (string.IsNullOrWhiteSpace(location)) throw new InvalidOperationException("The volume's storage root has no location.");
        return ResolvePath(location, volume.Attributes.GetString(CloudShellVolumeResourceTypeProvider.Attributes.SubPath), basePath);
    }

    private static string ResolvePath(string location, string? subPath, string basePath)
    {
        var root = Path.GetFullPath(location, basePath);
        var path = string.IsNullOrWhiteSpace(subPath) ? root : Path.GetFullPath(subPath, root);
        if (!string.IsNullOrWhiteSpace(subPath))
        {
            var relative = Path.GetRelativePath(root, path);
            if (Path.IsPathRooted(subPath) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidOperationException("A volume subpath must stay within its storage root.");
            var current = root;
            foreach (var part in relative.Split(Path.DirectorySeparatorChar))
            {
                current = Path.Combine(current, part);
                if (new DirectoryInfo(current).LinkTarget is not null)
                    throw new InvalidOperationException("A volume subpath must not traverse symbolic links.");
            }
        }
        // Mounts never create arbitrary paths implicitly. The host must provision managed volumes first.
        if (!Directory.Exists(path)) throw new InvalidOperationException("The volume directory is not provisioned on this execution host.");
        return path;
    }

    private static void ValidateMountField(string value)
    {
        if (value.Any(character => char.IsControl(character) || character is ',' or '"'))
            throw new InvalidOperationException("Volume mount paths cannot contain control characters, commas or quotes.");
    }
}

public static class FileSystemVolumeMountServiceCollectionExtensions
{
    public static IServiceCollection AddFileSystemVolumeMountResolver(this IServiceCollection services)
    {
        services.TryAddSingleton<IFileSystemVolumeMountResolver, FileSystemVolumeMountResolver>();
        return services;
    }
}
