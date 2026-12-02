using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CloudShell.ControlPlane.Providers;

/// <summary>Single-machine ownership journal. The directory must be persistent, private and shared by successive hosts.</summary>
internal sealed class DurableProcessOwnership : IDisposable
{
    private sealed record Identity(int Pid, long StartedUtcTicks);
    private sealed record Manifest(int Version, string Machine, string ResourceId, string Kind, string Phase, Identity[] Processes, string? Descriptor = null, int RestartCount = 0);
    private readonly FileStream ownershipLock;
    private readonly string path;
    private Manifest manifest;

    public DurableProcessOwnership(string directory, string resourceId, string kind)
    {
        if (!Path.IsPathFullyQualified(directory)) throw new ArgumentException("The ownership directory must be absolute.");
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(resourceId.ToUpperInvariant())));
        path = Path.Combine(directory, name + ".json");
        ownershipLock = new FileStream(Path.Combine(directory, name + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            manifest = File.Exists(path)
                ? JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path)) ?? throw new InvalidDataException()
                : new(1, Environment.MachineName, resourceId, kind, "Stopped", []);
            if (manifest.Version != 1 || manifest.Machine != Environment.MachineName ||
                !manifest.ResourceId.Equals(resourceId, StringComparison.OrdinalIgnoreCase) || manifest.Kind != kind ||
                manifest.Phase is not ("Stopped" or "Pending" or "Running") || manifest.Processes is null || manifest.RestartCount is < 0 or > 100 ||
                (manifest.Phase == "Running" && manifest.Processes.Length == 0) ||
                manifest.Processes.Any(p => p.Pid <= 0 || p.StartedUtcTicks <= 0) ||
                manifest.Processes.Select(p => p.Pid).Distinct().Count() != manifest.Processes.Length ||
                (manifest.Phase == "Stopped" && manifest.Processes.Length != 0))
                throw new InvalidDataException("Unrecognized ownership journal.");
        }
        catch { ownershipLock.Dispose(); throw; }
    }

    public bool IsPending => manifest.Phase == "Pending";
    public int RestartCount => manifest.RestartCount;
    public void SetRestartCount(int count) => Save(manifest with { RestartCount = count });

    public IReadOnlyList<Process> Reconcile(string? expectedDescriptor = null, int? expectedProcessCount = null)
    {
        if (manifest.Phase == "Pending")
            throw new InvalidOperationException("An interrupted launch requires operator reconciliation before another launch.");
        if (manifest.Phase == "Running" && expectedDescriptor is not null && manifest.Descriptor != expectedDescriptor)
            throw new InvalidOperationException("The runtime shape changed; explicitly stop or restart the existing unit.");
        if (manifest.Phase == "Running" && expectedProcessCount is { } count && manifest.Processes.Length != count)
            throw new InvalidDataException("The persisted process count does not match the runtime unit.");
        var processes = new List<Process>();
        try
        {
            foreach (var identity in manifest.Processes)
            {
                Process process;
                try { process = Process.GetProcessById(identity.Pid); }
                catch (ArgumentException) { throw new InvalidOperationException("Recorded process is absent; descendants and ownership require reconciliation."); }
                try
                {
                    if (process.HasExited) throw new InvalidOperationException("Recorded process exited without a confirmed cleanup record.");
                    if (process.StartTime.ToUniversalTime().Ticks != identity.StartedUtcTicks)
                        throw new InvalidOperationException("Process identity changed; ownership cannot be verified.");
                    processes.Add(process);
                }
                catch { process.Dispose(); throw; }
            }
            return processes;
        }
        catch { foreach (var process in processes) process.Dispose(); throw; }
    }

    public void Prepare(string? descriptor = null)
    {
        if (manifest.Phase != "Stopped")
            throw new InvalidOperationException("Previous ownership must be reconciled before launching.");
        Save(manifest with { Phase = "Pending", Processes = [], Descriptor = descriptor });
    }
    public void Track(Process process) => Save(manifest with
    {
        Processes = [.. manifest.Processes, new(process.Id, process.StartTime.ToUniversalTime().Ticks)]
    });
    public void Commit() => Save(manifest with { Phase = "Running" });
    public void Clear() => Save(manifest with { Phase = "Stopped", Processes = [] });

    private void Save(Manifest value)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temporary, options))
            {
                JsonSerializer.Serialize(stream, value);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
            manifest = value;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public void Dispose() => ownershipLock.Dispose();
}
