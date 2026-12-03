using System.Text.Json;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;

namespace CloudShell.ResourceHost;

/// <summary>In-memory device fixture, registered only with DesignPreview:Enabled.</summary>
public sealed class DesignPreviewDeviceManager : IDeviceRegistryRuntimeDeviceManager
{
    private readonly object gate = new();
    private readonly List<DeviceRegistryRuntimeDevice> devices = CreateDevices();

    public ValueTask<IReadOnlyList<DeviceRegistryRuntimeDevice>> ListDevicesAsync(Resource resource, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
            return ValueTask.FromResult<IReadOnlyList<DeviceRegistryRuntimeDevice>>(devices.Where(d => d.RegistryId == resource.Id).ToArray());
    }

    public ValueTask<DeviceRegistryRuntimeDevice> DisableDeviceAsync(Resource resource, string deviceId, string? reason = null, CancellationToken cancellationToken = default) =>
        Update(resource, deviceId, d => d with { Status = "disabled", Presence = "disabled", DisabledAt = DateTimeOffset.UtcNow, DisabledReason = reason }, cancellationToken);

    public ValueTask<DeviceRegistryRuntimeDevice> EnableDeviceAsync(Resource resource, string deviceId, CancellationToken cancellationToken = default) =>
        Update(resource, deviceId, d => d with { Status = "active", Presence = "stale", DisabledAt = null, DisabledReason = null }, cancellationToken);

    public ValueTask<DeviceRegistryRuntimeDevice> RevokeDeviceAsync(Resource resource, string deviceId, string? reason = null, CancellationToken cancellationToken = default) =>
        Update(resource, deviceId, d => d with { Status = "revoked", Presence = "revoked", RevokedAt = DateTimeOffset.UtcNow, RevokedReason = reason }, cancellationToken);

    public ValueTask RemoveDeviceAsync(Resource resource, string deviceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
            devices.RemoveAll(d => d.RegistryId == resource.Id && d.Id == deviceId);
        return ValueTask.CompletedTask;
    }

    public async ValueTask<DeviceRegistryRuntimeDeviceTwin> SetDesiredStateAsync(Resource resource, string deviceId, IReadOnlyDictionary<string, JsonElement> state, CancellationToken cancellationToken = default)
    {
        var device = await Update(resource, deviceId, d => d with
        {
            Twin = d.Twin with { Desired = new() { Version = d.Twin.Desired.Version + 1, UpdatedAt = DateTimeOffset.UtcNow, State = state.ToDictionary(p => p.Key, p => p.Value.Clone()) } }
        }, cancellationToken);
        return device.Twin;
    }

    private ValueTask<DeviceRegistryRuntimeDevice> Update(Resource resource, string id, Func<DeviceRegistryRuntimeDevice, DeviceRegistryRuntimeDevice> update, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            var index = devices.FindIndex(d => d.RegistryId == resource.Id && d.Id == id);
            if (index < 0) throw new InvalidOperationException("The preview device was not found.");
            return ValueTask.FromResult(devices[index] = update(devices[index]));
        }
    }

    private static List<DeviceRegistryRuntimeDevice> CreateDevices() =>
        Enumerable.Range(1, 4).Select(index => new DeviceRegistryRuntimeDevice(
            $"preview-device-{index}", "sample:devices",
            index == 1 ? "factory-europe-packaging-line-temperature-controller-001" : $"Warehouse sensor {index}",
            "device", "preview-identity", "preview:identity", $"sensor-{index}", $"preview-client-{index}",
            new Dictionary<string, string>(),
            new Dictionary<string, string> { ["platform"] = "Industrial gateway", ["operatingSystem"] = "Linux", ["osDescription"] = "Debian GNU/Linux 12 (bookworm)", ["osArchitecture"] = "Arm64", ["processArchitecture"] = "Arm64" },
            DateTimeOffset.UtcNow.AddDays(-30))
        {
            Status = index == 3 ? "disabled" : "active",
            Presence = index switch { 1 => "online", 2 => "stale", 3 => "disabled", _ => "unknown" },
            LastSeenAt = index == 4 ? null : DateTimeOffset.UtcNow.AddMinutes(-index),
            LastSeenTransport = "mqtt",
            EnrollmentProfileName = "European manufacturing gateways",
            EnrollmentProfileKind = "group",
            Twin = new()
            {
                Desired = new() { Version = 3, State = new Dictionary<string, JsonElement> { ["samplingIntervalSeconds"] = JsonSerializer.SerializeToElement(30) } },
                Reported = new() { Version = 2, State = new Dictionary<string, JsonElement> { ["temperatureCelsius"] = JsonSerializer.SerializeToElement(21.4), ["firmware"] = JsonSerializer.SerializeToElement("2.8.1") } }
            }
        }).ToList();
}
