namespace CloudShell.ControlPlane.Providers;

/// <summary>Provider-neutral execution boundary for a public HTTP endpoint.</summary>
public interface IEndpointTunnelRuntime
{
    ValueTask<IEndpointTunnelSession> StartAsync(Uri target, bool allowAnonymous, CancellationToken cancellationToken);
}

public interface IEndpointTunnelSession : IAsyncDisposable
{
    Uri PublicAddress { get; }
    bool IsRunning { get; }
}
