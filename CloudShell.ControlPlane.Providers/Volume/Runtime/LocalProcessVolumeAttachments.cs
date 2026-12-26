using CloudShell.Abstractions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.Providers;

/// <summary>Attaches volumes before process launch. The lease removes only attachment links, never volume data.</summary>
public interface ILocalProcessVolumeAttachments
{
    ValueTask<IDisposable> AttachAsync(Resource resource, string workingDirectory, CancellationToken cancellationToken = default);
}

/// <summary>Opt-in filesystem links for trusted local processes; not a sandbox or read-only mount implementation.</summary>
public sealed class LocalProcessVolumeAttachments(
    IServiceScopeFactory scopeFactory, IHostEnvironment hostEnvironment,
    DirectoryLocalVolumeProvisioner? localVolumes = null) : ILocalProcessVolumeAttachments
{
    public async ValueTask<IDisposable> AttachAsync(Resource resource, string workingDirectory, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var mounts = FileSystemVolumeMountResolver.GetMounts(resource);
        if (string.IsNullOrWhiteSpace(workingDirectory) || !Path.IsPathFullyQualified(workingDirectory) || !Directory.Exists(workingDirectory))
            throw new InvalidOperationException("Local-process mounts require an existing absolute working directory.");
        var root = Path.GetFullPath(workingDirectory);
        var targets = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var mount in mounts)
        {
            if (mount.ReadOnly)
                throw new InvalidOperationException("Read-only mounts require an enforcing runtime adapter; filesystem links cannot enforce read-only access.");
            if (string.IsNullOrWhiteSpace(mount.TargetPath) || Path.IsPathRooted(mount.TargetPath) ||
                mount.TargetPath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is ".." or "."))
                throw new InvalidOperationException("Local-process mount targets must be relative paths inside the working directory without traversal.");
            var target = Path.GetFullPath(mount.TargetPath, root);
            if (target == root || !targets.Add(target)) throw new InvalidOperationException("Local-process mount targets must be distinct.");
            // Require existing parents: never create or replace user-owned directories.
            var parent = Path.GetDirectoryName(target)!;
            if (!Directory.Exists(parent)) throw new InvalidOperationException("Create mount parent directories before starting the process.");
            for (var current = new DirectoryInfo(parent); current is not null; current = current.Parent)
                if (current.LinkTarget is not null) throw new InvalidOperationException("Mount targets must not traverse symbolic links.");
            if (File.Exists(target) || Directory.Exists(target) || new DirectoryInfo(target).LinkTarget is not null)
                throw new InvalidOperationException("A mount target already exists; existing files, directories, and links are never replaced.");
        }
        using var scope = scopeFactory.CreateScope();
        var snapshot = await scope.ServiceProvider.GetRequiredService<ResourceGraphModel>().GetSnapshotAsync(cancellationToken);
        var graph = scope.ServiceProvider.GetRequiredService<ResourceGraphResolver>().ResolveResourceAndDependencies(snapshot, resource.EffectiveResourceId);
        if (graph.HasErrors) throw new InvalidOperationException("Volume dependencies could not be resolved.");
        var resolved = new List<(string Target, string Source)>();
        foreach (var mount in mounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var volume = graph.Resources.SingleOrDefault(r => string.Equals(r.EffectiveResourceId, mount.Volume, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("A mounted volume could not be resolved.");
            if (string.Equals(volume.Attributes.GetString(CloudShellVolumeResourceTypeProvider.Attributes.AccessMode), "ReadOnlyMany", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Read-only volumes require an enforcing runtime adapter.");
            var source = await FileSystemVolumeMountResolver.ResolveSourceAsync(volume, graph.Resources, hostEnvironment.ContentRootPath, localVolumes, cancellationToken,
                scope.ServiceProvider.GetService<IResourceStorage>());
            resolved.Add((Path.GetFullPath(mount.TargetPath, root), source));
        }
        var lease = new AttachmentLease();
        try
        {
            foreach (var (target, source) in resolved)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Directory.CreateSymbolicLink(target, source);
                lease.Links.Add((target, source));
            }
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }

    private sealed class AttachmentLease : IDisposable
    {
        public List<(string Target, string Source)> Links { get; } = [];
        public void Dispose()
        {
            foreach (var (target, source) in Links.AsEnumerable().Reverse())
            {
                // A workload may replace a link. Never remove the replacement or follow it.
                if (new DirectoryInfo(target).LinkTarget == source) Directory.Delete(target);
            }
            Links.Clear();
        }
    }
}

public static class LocalProcessVolumeAttachmentServiceCollectionExtensions
{
    public static IServiceCollection AddLocalProcessVolumeAttachments(this IServiceCollection services)
    {
        services.TryAddSingleton<ILocalProcessVolumeAttachments, LocalProcessVolumeAttachments>();
        return services;
    }
}
