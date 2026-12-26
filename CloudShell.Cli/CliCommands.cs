using CloudShell.Abstractions.ResourceManager;
using ResourceDefinitionApplyMode = CloudShell.ResourceModel.ResourceDefinitionApplyMode;

namespace CloudShell.Cli;

internal abstract record CliCommand;

internal sealed record HelpCommand : CliCommand;

internal sealed record RunCommand(
    string TemplatePath,
    string? HostProject,
    string DataDirectory,
    string? HostSettingsPath,
    Uri Url,
    string? BearerToken,
    int TimeoutSeconds,
    ResourceDefinitionApplyMode Mode) : CliCommand;

internal sealed record ControlPlaneStartCommand(
    string StateDirectory,
    string? HostProject,
    string? DataDirectory,
    string? HostSettingsPath,
    Uri Url,
    string? BearerToken,
    bool NoBuild,
    int TimeoutSeconds) : CliCommand;

internal sealed record ControlPlaneStopCommand(
    string StateDirectory) : CliCommand;

internal sealed record ControlPlaneStatusCommand(
    string StateDirectory,
    string? BearerToken) : CliCommand;

internal sealed record UiOpenCommand(
    string StateDirectory,
    Uri? Url) : CliCommand;

internal sealed record TemplateApplyCommand(
    bool Preview,
    string? ReviewToken,
    string TemplatePath,
    string StateDirectory,
    Uri? ControlPlaneUrl,
    string? BearerToken,
    bool StartControlPlane,
    string? HostProject,
    string? DataDirectory,
    string? HostSettingsPath,
    Uri StartUrl,
    bool NoBuild,
    int TimeoutSeconds,
    ResourceDefinitionApplyMode Mode) : CliCommand;

internal sealed record ResourceListCommand(
    string StateDirectory,
    Uri? ControlPlaneUrl,
    string? BearerToken,
    string? ResourceType,
    ResourceClass? ResourceClass,
    bool? IsRegistered) : CliCommand;

internal sealed record ResourceShowCommand(
    string ResourceId,
    string StateDirectory,
    Uri? ControlPlaneUrl,
    string? BearerToken) : CliCommand;

internal sealed record ResourceActionExecuteCommand(
    string ResourceId,
    string ActionId,
    string StateDirectory,
    Uri? ControlPlaneUrl,
    string? BearerToken,
    bool StartDependencies,
    bool IgnoreDependentWarning) : CliCommand;

internal sealed record HostNameAddCommand(
    string HostName,
    string Address,
    string? HostsFile,
    bool DryRun) : CliCommand;

internal sealed record HostNameRemoveCommand(
    string HostName,
    string? HostsFile,
    bool DryRun) : CliCommand;
