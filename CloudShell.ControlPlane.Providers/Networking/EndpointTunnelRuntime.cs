namespace CloudShell.ControlPlane.Providers;

/// <summary>Provider-neutral execution boundary for a public HTTP endpoint.</summary>
public interface IEndpointTunnelRuntime
{
    ValueTask<IEndpointTunnelSession> StartAsync(Uri target, bool allowAnonymous, CancellationToken cancellationToken);

    ValueTask<IEndpointTunnelSession> StartAsync(Uri target, EndpointTunnelConfiguration configuration, CancellationToken cancellationToken)
    {
        if (configuration.Validate() is { } error) throw new InvalidOperationException(error);
        if (configuration.UrlMode != "temporary")
            throw new InvalidOperationException("This tunnel runtime does not support reserved URLs.");
        return StartAsync(target, configuration.Access == "public", cancellationToken);
    }
}

public interface IEndpointTunnelSession : IAsyncDisposable
{
    Uri PublicAddress { get; }
    bool IsRunning { get; }
}
