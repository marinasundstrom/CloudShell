namespace CloudShell.ControlPlane.Providers;

public sealed class ExecutableStopExecutionHandler(IExecutableApplicationRuntimeController? controller = null)
    : ExecutableLifecycleExecutionHandler(false, controller);
public sealed class ExecutableRestartExecutionHandler(IExecutableApplicationRuntimeController? controller = null)
    : ExecutableLifecycleExecutionHandler(true, controller);

public abstract class ExecutableLifecycleExecutionHandler(bool restart, IExecutableApplicationRuntimeController? controller) : IProviderExecutionHandler
{
    public string InstructionType => restart ? ProviderExecutionInstructionTypes.ExecutableApplicationRestart : ProviderExecutionInstructionTypes.ExecutableApplicationStop;
    public IReadOnlyList<string> Capabilities => [ProviderExecutionCapabilities.Processes];
    public async ValueTask<ProviderExecutionResult> ExecuteAsync(ProviderExecutionRequest request, CancellationToken cancellationToken = default)
    {
        var context = request.TryCreateProjectionExecutionContext();
        if (context is null) return ProviderExecutionResult.Unavailable(request, ProviderExecutionDiagnosticCodes.ResourceSnapshotMissing,
            "Executable lifecycle operations require a resource snapshot.");
        if (controller is not IExecutableApplicationLifecycleController lifecycle)
            return ProviderExecutionResult.Unavailable(request, "application.executable.lifecycleMissing", "The host runtime does not support executable stop/restart operations.");
        var diagnostics = restart ? await lifecycle.RestartAsync(context.Resource, cancellationToken) : await lifecycle.StopAsync(context.Resource, cancellationToken);
        return diagnostics.Any(d => d.Severity == ResourceDefinitionDiagnosticSeverity.Error)
            ? ProviderExecutionResult.Failed(request, diagnostics) : ProviderExecutionResult.Succeeded(request, diagnostics: diagnostics);
    }
}

internal sealed class ExecutableApplicationHostLifetime(IExecutableApplicationRuntimeController controller) : Microsoft.Extensions.Hosting.IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (controller is ExecutableApplicationProcessRuntimeController processes) await processes.DisposeAsync();
    }
}
