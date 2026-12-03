namespace CloudShell.ControlPlane.Providers;

public sealed class SecretsVaultRuntimeOptions
{
    public BuiltInServiceRuntimeMode RuntimeMode { get; set; } = BuiltInServiceRuntimeMode.Process;

    public string ContainerImage { get; set; } = "cloudshell:secrets-vault-local";

    public string ServiceProjectPath { get; set; } =
        "CloudShell.SecretsVaultService/CloudShell.SecretsVaultService.csproj";

    public string? ServiceWorkingDirectory { get; set; }

    public string DefinitionsDirectory { get; set; } = Path.Combine(
        Path.GetTempPath(),
        "CloudShell.ResourceModel",
        "SecretsVault");

    public TimeSpan StartupTimeout { get; set; } = TimeSpan.FromSeconds(60);

    public IList<SecretsVaultRuntimeSecret> Secrets { get; } = [];

    public IList<SecretsVaultRuntimeCertificate> Certificates { get; } = [];

    public string? ServiceAuthenticationIssuer { get; set; }

    public string? ServiceAuthenticationAudience { get; set; }

    public string? ServiceAuthenticationSigningKeyPem { get; set; }
}

public sealed record SecretsVaultRuntimeSecret(
    string Name,
    string Value,
    string? Version = null);

public sealed record SecretsVaultRuntimeCertificate(
    string Name,
    string Value,
    string? Version = null,
    string? ContentType = null,
    string? Thumbprint = null,
    string? Subject = null,
    DateTimeOffset? NotBefore = null,
    DateTimeOffset? Expires = null,
    bool? HasPrivateKey = null);

public interface ISecretsVaultRuntimeController
{
    ResourceWebAppRuntimeStatus GetStatus(Resource resource);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default);
}

public interface ISecretsVaultRuntimeMonitor
{
    ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default);
}

public sealed class SecretsVaultProcessRuntimeController(
    SecretsVaultRuntimeOptions? options = null,
    Microsoft.Extensions.Options.IOptions<ProcessRuntimeSupervisionOptions>? supervisionOptions = null) :
    ISecretsVaultRuntimeController,
    ISecretsVaultRuntimeMonitor,
    IDisposable,
    IAsyncDisposable
{
    private readonly SecretsVaultRuntimeOptions _options =
        options ?? new SecretsVaultRuntimeOptions();
    private readonly ResourceWebAppProcessRuntime _runtime = new(supervisionOptions?.Value);

    public ResourceWebAppRuntimeStatus GetStatus(Resource resource) =>
        _runtime.GetStatus(resource);

    public async ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        await _runtime.GetMonitoringSnapshotAsync(resourceId, cancellationToken);

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default) =>
        await _runtime.ExecuteAsync(
            resource,
            operationId,
            SecretsVaultResourceTypeProvider.Attributes.Endpoint,
            new ResourceWebAppProcessOptions(
                _options.ServiceProjectPath,
                "CloudShell__SecretsVaultService__DefinitionsPath",
                "CloudShell__SecretsVaultService__ResourceId",
                "secrets-vaults.json",
                _options.StartupTimeout)
            {
                ServiceWorkingDirectory = _options.ServiceWorkingDirectory,
                DefinitionsDirectory = _options.DefinitionsDirectory,
                EnvironmentVariables = CreateEnvironmentVariables(_options)
            },
            (resource, endpoint) => CreateDefinition(_options, resource, endpoint),
            "secrets.vault",
            "Secrets Vault",
            cancellationToken);

    public async ValueTask DisposeAsync() =>
        await _runtime.DisposeAsync();

    public void Dispose() =>
        _runtime.Dispose();

    internal static object CreateDefinition(
        SecretsVaultRuntimeOptions options,
        Resource resource,
        string? endpoint) =>
        new
        {
            id = resource.EffectiveResourceId,
            name = resource.Name,
            displayName = resource.State.DisplayName,
            endpoint,
            secrets = options.Secrets.Select(secret => new
            {
                secret.Name,
                secret.Value,
                secret.Version
            }).ToArray(),
            certificates = options.Certificates.Select(certificate => new
            {
                certificate.Name,
                certificate.Value,
                certificate.Version,
                certificate.ContentType,
                certificate.Thumbprint,
                certificate.Subject,
                certificate.NotBefore,
                certificate.Expires,
                certificate.HasPrivateKey
            }).ToArray(),
            healthChecks = Array.Empty<object>()
        };

    internal static IReadOnlyDictionary<string, string> CreateEnvironmentVariables(
        SecretsVaultRuntimeOptions options)
    {
        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Authentication__BuiltInAuthority__Enabled"] = "true"
        };

        AddIfNotWhiteSpace(
            variables,
            "Authentication__BuiltInAuthority__Issuer",
            options.ServiceAuthenticationIssuer);
        AddIfNotWhiteSpace(
            variables,
            "Authentication__BuiltInAuthority__Audience",
            options.ServiceAuthenticationAudience);
        AddIfNotWhiteSpace(
            variables,
            "Authentication__BuiltInAuthority__SigningKeyPem",
            options.ServiceAuthenticationSigningKeyPem);

        return variables;
    }

    private static void AddIfNotWhiteSpace(
        IDictionary<string, string> variables,
        string name,
        string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            variables[name] = value;
        }
    }
}

public sealed class SecretsVaultContainerRuntimeController(
    IContainerHostRuntime containerHostRuntime,
    SecretsVaultRuntimeOptions? options = null,
    CloudShell.Abstractions.ResourceManager.ResourceEnvironmentScope? environmentScope = null) :
    ISecretsVaultRuntimeController,
    ISecretsVaultRuntimeMonitor,
    IDisposable,
    IAsyncDisposable
{
    private readonly SecretsVaultRuntimeOptions _options =
        options ?? new SecretsVaultRuntimeOptions();
    private readonly ResourceWebAppContainerRuntime _runtime = new(containerHostRuntime, environmentScope);

    public ResourceWebAppRuntimeStatus GetStatus(Resource resource) =>
        _runtime.GetStatus(resource);

    public ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResourceProcessMonitoringSnapshot?>(null);

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default) =>
        await _runtime.ExecuteAsync(
            resource,
            operationId,
            SecretsVaultResourceTypeProvider.Attributes.Endpoint,
            new ResourceWebAppContainerOptions(
                _options.ContainerImage,
                "secrets-vault",
                "CloudShell__SecretsVaultService__DefinitionsPath",
                "CloudShell__SecretsVaultService__ResourceId",
                "secrets-vaults.json",
                _options.StartupTimeout)
            {
                DefinitionsDirectory = _options.DefinitionsDirectory,
                EnvironmentVariables = SecretsVaultProcessRuntimeController.CreateEnvironmentVariables(
                    _options)
            },
            (resource, endpoint) => SecretsVaultProcessRuntimeController.CreateDefinition(
                _options,
                resource,
                endpoint),
            "secrets.vault",
            "Secrets Vault",
            cancellationToken);

    public async ValueTask DisposeAsync() => await _runtime.DisposeAsync();

    public void Dispose() => _runtime.DisposeAsync().AsTask().GetAwaiter().GetResult();

}

public sealed class NoopSecretsVaultRuntimeController :
    ISecretsVaultRuntimeController,
    ISecretsVaultRuntimeMonitor
{
    public ResourceWebAppRuntimeStatus GetStatus(Resource resource) =>
        ResourceWebAppRuntimeStatus.Unknown;

    public ValueTask<ResourceProcessMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<ResourceProcessMonitoringSnapshot?>(null);

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
        [
            SecretsVaultRuntimeReadiness.CreateMissingDiagnostic(resource, operationId)
        ]);
}

internal static class SecretsVaultRuntimeReadiness
{
    public const string DiagnosticCode = "secrets.vault.runtimeControllerMissing";

    public static bool IsMissing(ISecretsVaultRuntimeController? runtimeController) =>
        runtimeController is null or NoopSecretsVaultRuntimeController;

    public static string CreateMissingReason(Resource resource, ResourceOperationId operationId) =>
        $"Secrets Vault resource '{resource.EffectiveResourceId}' cannot execute '{operationId}' because no Secrets Vault runtime controller is registered.";

    public static ResourceDefinitionDiagnostic CreateMissingDiagnostic(
        Resource resource,
        ResourceOperationId operationId) =>
        ResourceDefinitionDiagnostic.Error(
            DiagnosticCode,
            CreateMissingReason(resource, operationId),
            resource.EffectiveResourceId);
}
