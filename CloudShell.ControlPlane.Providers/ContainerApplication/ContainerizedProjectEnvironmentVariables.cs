using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Providers;

internal static class ContainerizedProjectEnvironmentVariables
{
    public static async ValueTask<IReadOnlyList<EnvironmentVariableAssignment>> ResolveAsync(
        Resource resource,
        CancellationToken cancellationToken,
        IReadOnlyList<IAspNetCoreProjectRuntimeEnvironmentProvider> aspNetCoreEnvironmentProviders,
        IReadOnlyList<IJavaScriptAppRuntimeEnvironmentProvider> javaScriptEnvironmentProviders,
        IReadOnlyList<IJavaAppRuntimeEnvironmentProvider> javaEnvironmentProviders,
        IReadOnlyList<IGoAppRuntimeEnvironmentProvider> goEnvironmentProviders,
        IReadOnlyList<IPythonAppRuntimeEnvironmentProvider> pythonEnvironmentProviders)
    {
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var variable in ContainerizedProjectEnvironmentVariables.Read(resource))
        {
            Add(variables, variable.Name, variable.Value);
        }

        await AddResolvedAsync(variables, aspNetCoreEnvironmentProviders, resource, cancellationToken);
        await AddResolvedAsync(variables, javaScriptEnvironmentProviders, resource, cancellationToken);
        await AddResolvedAsync(variables, javaEnvironmentProviders, resource, cancellationToken);
        await AddResolvedAsync(variables, goEnvironmentProviders, resource, cancellationToken);
        await AddResolvedAsync(variables, pythonEnvironmentProviders, resource, cancellationToken);

        return variables
            .Select(variable => new EnvironmentVariableAssignment(variable.Key, variable.Value))
            .ToArray();
    }

    private static async ValueTask AddResolvedAsync<TProvider>(
        Dictionary<string, string> variables,
        IReadOnlyList<TProvider> providers,
        Resource resource,
        CancellationToken cancellationToken)
        where TProvider : class
    {
        foreach (var provider in providers)
        {
            IReadOnlyDictionary<string, string> resolved = provider switch
            {
                IAspNetCoreProjectRuntimeEnvironmentProvider typed =>
                    await typed.ResolveAsync(resource, cancellationToken),
                IJavaScriptAppRuntimeEnvironmentProvider typed =>
                    await typed.ResolveAsync(resource, cancellationToken),
                IJavaAppRuntimeEnvironmentProvider typed =>
                    await typed.ResolveAsync(resource, cancellationToken),
                IGoAppRuntimeEnvironmentProvider typed =>
                    await typed.ResolveAsync(resource, cancellationToken),
                IPythonAppRuntimeEnvironmentProvider typed =>
                    await typed.ResolveAsync(resource, cancellationToken),
                _ => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            };

            foreach (var (name, value) in resolved)
            {
                Add(variables, name, value);
            }
        }
    }

    private static void Add(
        Dictionary<string, string> variables,
        string name,
        string? value)
    {
        if (!string.IsNullOrWhiteSpace(name) &&
            value is not null)
        {
            variables[name.Trim()] = value;
        }
    }

    public static IReadOnlyList<EnvironmentVariableAssignment> Read(Resource resource)
    {
        ArgumentNullException.ThrowIfNull(resource);

        var environment = new List<EnvironmentVariableAssignment>();
        Add(
            environment,
            ProjectEnvironmentVariableReader.ReadJavaScriptApp(resource.Attributes));
        Add(
            environment,
            ProjectEnvironmentVariableReader.ReadJavaApp(resource.Attributes));
        Add(
            environment,
            ProjectEnvironmentVariableReader.ReadAspNetCoreProject(resource.Attributes));
        Add(
            environment,
            ProjectEnvironmentVariableReader.ReadGoApp(resource.Attributes));
        Add(
            environment,
            ProjectEnvironmentVariableReader.ReadPythonApp(resource.Attributes));
        return environment;
    }

    private static void Add(
        List<EnvironmentVariableAssignment> environment,
        IReadOnlyDictionary<string, JavaScriptAppEnvironmentVariableValue>? values)
    {
        if (values is null)
        {
            return;
        }

        foreach (var (name, value) in values)
        {
            AddLiteral(environment, name, value.Value);
        }
    }

    private static void Add(
        List<EnvironmentVariableAssignment> environment,
        IReadOnlyDictionary<string, JavaAppEnvironmentVariableValue>? values)
    {
        if (values is null)
        {
            return;
        }

        foreach (var (name, value) in values)
        {
            AddLiteral(environment, name, value.Value);
        }
    }

    private static void Add(
        List<EnvironmentVariableAssignment> environment,
        IReadOnlyDictionary<string, AspNetCoreProjectEnvironmentVariableValue>? values)
    {
        if (values is null)
        {
            return;
        }

        foreach (var (name, value) in values)
        {
            AddLiteral(environment, name, value.Value);
        }
    }

    private static void Add(
        List<EnvironmentVariableAssignment> environment,
        IReadOnlyDictionary<string, GoAppEnvironmentVariableValue>? values)
    {
        if (values is null)
        {
            return;
        }

        foreach (var (name, value) in values)
        {
            AddLiteral(environment, name, value.Value);
        }
    }

    private static void Add(
        List<EnvironmentVariableAssignment> environment,
        IReadOnlyDictionary<string, PythonAppEnvironmentVariableValue>? values)
    {
        if (values is null)
        {
            return;
        }

        foreach (var (name, value) in values)
        {
            AddLiteral(environment, name, value.Value);
        }
    }

    private static void AddLiteral(
        List<EnvironmentVariableAssignment> environment,
        string name,
        string? value)
    {
        if (string.IsNullOrWhiteSpace(name) ||
            value is null)
        {
            return;
        }

        environment.Add(new EnvironmentVariableAssignment(name.Trim(), value));
    }
}
