namespace CloudShell.ControlPlane.Providers;

/// <summary>Host-local readiness for the explicitly registered CloudShell WebUI target.</summary>
public sealed class CloudShellWebUiTunnelTarget
{
    public const string ResourceId = "cloudshell:webui";
    private Uri? _address;
    public static Uri SelectBoundAddress(IEnumerable<string> addresses, string? selected = null)
    {
        var candidates = addresses.Select(value => Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null)
            .Where(uri => uri is not null && uri.IsLoopback).Cast<Uri>().Distinct().ToArray();
        var address = selected is null ? candidates.SingleOrDefault() : candidates.SingleOrDefault(uri => uri == new Uri(selected));
        if (address is null) throw new InvalidOperationException("Select one bound loopback CloudShell address.");
        DevTunnelCliRuntime.ValidateTarget(address);
        return address;
    }

    public void Activate(Uri address)
    {
        DevTunnelCliRuntime.ValidateTarget(address);
        Volatile.Write(ref _address, address);
    }
    public void Deactivate() => Volatile.Write(ref _address, null);
    public bool IsAvailable(Uri address) => Volatile.Read(ref _address) == address;
}
