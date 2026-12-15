using System.Globalization;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Hosting.ResourceManager;

internal static class StorageVolumeInventory
{
    internal static bool IsOwnedVolume(Resource resource, string storageId) =>
        string.Equals(resource.EffectiveTypeId, "cloudshell.volume", StringComparison.OrdinalIgnoreCase) &&
        (string.Equals(resource.ParentResourceId, storageId, StringComparison.OrdinalIgnoreCase) ||
            resource.ResourceAttributes.TryGetValue(ResourceAttributeNames.VolumeStorageResourceId, out var storageResourceId) &&
            string.Equals(storageResourceId, storageId, StringComparison.OrdinalIgnoreCase));

    internal static Dictionary<string, List<StorageVolumeConsumerView>> IndexConsumers(
        Resource[] volumes, IReadOnlyList<Resource> resources, ResourceOrchestrationCatalogSnapshot catalog)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var index = volumes.ToDictionary(volume => volume.Id, _ => new List<StorageVolumeConsumerView>(), comparer);
        foreach (var resource in resources.OrderBy(r => ResourceDisplayLabels.GetQualifiedLabel(r), comparer))
        {
            var mounts = catalog.Workloads.TryGetValue(resource.Id, out var workload)
                ? workload.WorkloadVolumeMounts : [];
            var byVolume = mounts.ToLookup(mount => mount.NormalizedVolumeReference, comparer);
            foreach (var id in resource.DependsOn.Union(byVolume.Select(group => group.Key), comparer))
            {
                if (!comparer.Equals(resource.Id, id) && index.TryGetValue(id, out var consumers))
                {
                    consumers.Add(new(resource, byVolume[id].OrderBy(mount => mount.NormalizedTargetPath, comparer).ToArray()));
                }
            }
        }

        return index;
    }

    internal static string? FormatMaxSize(Resource volume, bool includeBytes = false)
    {
        if (volume.ResourceAttributes.TryGetValue(ResourceAttributeNames.VolumeMaxSizeBytes, out var value) != true ||
            !long.TryParse(value, out var maxSizeBytes) ||
            maxSizeBytes <= 0)
        {
            return null;
        }

        return includeBytes
            ? $"{FormatBytes(maxSizeBytes)} ({maxSizeBytes.ToString(CultureInfo.InvariantCulture)} bytes)"
            : FormatBytes(maxSizeBytes);
    }

    private static string FormatBytes(double value)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return $"{value.ToString(unitIndex == 0 ? "0" : "0.##", CultureInfo.InvariantCulture)} {units[unitIndex]}";
    }
}

internal sealed record StorageVolumeConsumerView(
    Resource Resource,
    IReadOnlyList<ResourceVolumeMount> Mounts);
