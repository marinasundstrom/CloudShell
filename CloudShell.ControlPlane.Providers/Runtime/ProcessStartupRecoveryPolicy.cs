using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ManagedResource = CloudShell.Abstractions.ResourceManager.Resource;

namespace CloudShell.ControlPlane.Providers;

internal sealed class ProcessStartupRecoveryPolicy(IServiceProvider services) : IResourceStartupRecoveryPolicy
{
    public bool CanRecover(ManagedResource resource)
    {
        if (resource.EffectiveTypeId == ExecutableApplicationResourceTypeProvider.ResourceTypeId.ToString())
            return services.GetService<IExecutableApplicationRuntimeController>() is ExecutableApplicationProcessRuntimeController &&
                IsDurable(services.GetService<IOptions<ExecutableProcessRuntimeOptions>>()?.Value.OwnershipDirectory);
        if (!IsDurable(services.GetService<IOptions<ProcessRuntimeSupervisionOptions>>()?.Value.OwnershipDirectory)) return false;
        return resource.EffectiveTypeId switch
        {
            "application.dotnet-app" => services.GetService<IAspNetCoreProjectRuntimeController>() is AspNetCoreProjectProcessRuntimeController,
            "application.javascript-app" => services.GetService<IJavaScriptAppRuntimeController>() is JavaScriptAppProcessRuntimeController,
            "application.python-app" => services.GetService<IPythonAppRuntimeController>() is PythonAppProcessRuntimeController,
            "application.go-app" => services.GetService<IGoAppRuntimeController>() is GoAppProcessRuntimeController,
            "application.java-app" => services.GetService<IJavaAppRuntimeController>() is JavaAppProcessRuntimeController,
            "configuration.store" => services.GetService<IConfigurationStoreRuntimeController>() is ConfigurationStoreProcessRuntimeController,
            "secrets.vault" => services.GetService<ISecretsVaultRuntimeController>() is SecretsVaultProcessRuntimeController,
            "iot.device-registry" => services.GetService<IDeviceRegistryRuntimeController>() is DeviceRegistryProcessRuntimeController,
            "event.broker" => services.GetService<IEventBrokerRuntimeController>() is EventBrokerProcessRuntimeController,
            "application.container-app" => services.GetService<IOptions<LocalContainerApplicationProcessRuntimeOptions>>()?.Value.Applications.ContainsKey(resource.Id) == true &&
                services.GetService<LocalContainerApplicationProcessRuntimeBridge>() is not null,
            _ => false
        };
    }

    private static bool IsDurable(string? directory) => !string.IsNullOrWhiteSpace(directory) && Path.IsPathFullyQualified(directory);
}
