using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CloudShell.ControlPlane.Providers;

internal sealed class ContainerScalingRecoveryService(
    ILocalDockerContainerApplicationRuntimeBridge runtime,
    ILogger<ContainerScalingRecoveryService> logger) : BackgroundService
{
    // Make the first recovery pass before the host announces readiness.
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!await TryRecoverAsync(cancellationToken)) await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        do { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
        while (!await TryRecoverAsync(stoppingToken));
    }

    private async Task<bool> TryRecoverAsync(CancellationToken token)
    {
        try { return await runtime.RearmScalingAsync(token); }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Unable to read armed container apps; recovery will retry.");
            return false;
        }
    }
}
