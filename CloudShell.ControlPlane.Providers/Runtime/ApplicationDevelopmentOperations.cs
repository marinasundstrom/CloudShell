using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudShell.ControlPlane.Providers;

public sealed class ApplicationRebuildOperationProvider(IServiceProvider? services = null, IProviderExecutionDispatcher? dispatcher = null)
    : ApplicationDevelopmentOperationProvider(ApplicationDevelopmentBuild.Rebuild, services, dispatcher);
public sealed class ApplicationRebuildAndRestartOperationProvider(IServiceProvider? services = null, IProviderExecutionDispatcher? dispatcher = null)
    : ApplicationDevelopmentOperationProvider(ApplicationDevelopmentBuild.RebuildAndRestart, services, dispatcher);

public abstract class ApplicationDevelopmentOperationProvider(ResourceOperationId id, IServiceProvider? services, IProviderExecutionDispatcher? dispatcher)
    : IResourceOperationProvider, IResourceOperationProjector
{
    public ResourceOperationId OperationId => id;
    public ResourceDefinitionValueSource ResolutionLevel => ResourceDefinitionValueSource.TypeDefinition;
    public bool CanHandle(Resource resource, ResourceOperationResolution operation) => operation.Id == id && operation.IsAvailable &&
        resource.Type.TypeId.Value is "application.dotnet-app" or "application.java-app" or "application.javascript-app" or "application.go-app" or "application.python-app";
    public bool CanProject(Resource resource, ResourceOperationResolution operation) => CanHandle(resource, operation);
    public ValueTask<ResourceDefinitionValidationResult> ValidateAsync(Resource resource, ResourceOperationResolution operation,
        ResourceProviderContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(ResourceDefinitionValidationResult.Success);
    public ValueTask<IResourceOperationProjection> ProjectAsync(Resource resource, ResourceOperationResolution operation,
        ResourceOperationProjectionContext context, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IResourceOperationProjection>(new ApplicationDevelopmentOperation(
            context.ExecutionContext ?? new(resource), operation, services is null ? null : ApplicationDevelopmentServices.Find(services, resource), dispatcher ?? new InProcessProviderExecutionDispatcher([])));
}

internal sealed class ApplicationDevelopmentOperation(ResourceProjectionExecutionContext context, ResourceOperationResolution definition,
    IApplicationDevelopmentRuntime? runtime, IProviderExecutionDispatcher dispatcher) : IResourceOperationExecutorProjection
{
    public ResourceProjectionExecutionContext Context => context;
    public Resource Resource => context.Resource;
    public ResourceOperationResolution Definition => definition;
    public ResourceOperationId OperationId => definition.Id;
    public bool IsAvailable => definition.IsAvailable && runtime?.CanBuild(Resource) == true;
    public string? UnavailableReason => IsAvailable ? null : "A source build configuration and development build runtime are required.";
    public ValueTask<bool> CanExecuteAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(IsAvailable);
    public async ValueTask<ResourceOperationExecutionResult> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAvailable) return new(Resource, OperationId, [ResourceDefinitionDiagnostic.Error("application.buildUnavailable", UnavailableReason!, Resource.EffectiveResourceId)]);
        var result = await dispatcher.ExecuteAsync(ProviderExecutionRequests.CreateForResource(Resource, OperationId.Value,
            "application." + OperationId.Value, [ProviderExecutionCapabilities.Processes], context.Resources), cancellationToken);
        return result.ToResourceOperationExecutionResult(Resource, OperationId);
    }
}

public sealed class ApplicationRebuildExecutionHandler(IServiceProvider services) : ApplicationDevelopmentExecutionHandler(false, services);
public sealed class ApplicationRebuildAndRestartExecutionHandler(IServiceProvider services) : ApplicationDevelopmentExecutionHandler(true, services);
public abstract class ApplicationDevelopmentExecutionHandler(bool restart, IServiceProvider services) : IProviderExecutionHandler
{
    public string InstructionType => "application." + (restart ? ApplicationDevelopmentBuild.RebuildAndRestart : ApplicationDevelopmentBuild.Rebuild);
    public IReadOnlyList<string> Capabilities => [ProviderExecutionCapabilities.Processes];
    public async ValueTask<ProviderExecutionResult> ExecuteAsync(ProviderExecutionRequest request, CancellationToken cancellationToken = default)
    {
        var resource = request.TryCreateProjectionExecutionContext()?.Resource;
        var runtime = resource is null ? null : ApplicationDevelopmentServices.Find(services, resource);
        if (resource is null || runtime?.CanBuild(resource) != true)
            return ProviderExecutionResult.Unavailable(request, "application.buildUnavailable", "No supported development build runtime is configured.");
        var diagnostics = await runtime.RebuildAsync(resource, restart, cancellationToken);
        return diagnostics.Any(d => d.Severity == ResourceDefinitionDiagnosticSeverity.Error)
            ? ProviderExecutionResult.Failed(request, diagnostics) : ProviderExecutionResult.Succeeded(request, diagnostics: diagnostics);
    }
}

internal static class ApplicationDevelopmentServices
{
    public static IApplicationDevelopmentRuntime? Find(IServiceProvider services, Resource resource) => resource.Type.TypeId.Value switch
    {
        "application.dotnet-app" => services.GetService<IAspNetCoreProjectRuntimeController>() as IApplicationDevelopmentRuntime,
        "application.java-app" => services.GetService<IJavaAppRuntimeController>() as IApplicationDevelopmentRuntime,
        "application.javascript-app" => services.GetService<IJavaScriptAppRuntimeController>() as IApplicationDevelopmentRuntime,
        "application.go-app" => services.GetService<IGoAppRuntimeController>() as IApplicationDevelopmentRuntime,
        "application.python-app" => services.GetService<IPythonAppRuntimeController>() as IApplicationDevelopmentRuntime,
        _ => null
    };
    public static void AddApplicationDevelopmentOperations(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProvider, ApplicationRebuildOperationProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProvider, ApplicationRebuildAndRestartOperationProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProjector, ApplicationRebuildOperationProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProjector, ApplicationRebuildAndRestartOperationProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProviderExecutionHandler, ApplicationRebuildExecutionHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProviderExecutionHandler, ApplicationRebuildAndRestartExecutionHandler>());
    }
}
