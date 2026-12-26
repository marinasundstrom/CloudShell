namespace CloudShell.Abstractions.ControlPlane;

/// <summary>Public device client registration. A null authority selects the installation's own approval page.</summary>
public sealed record CloudShellLogin(string ClientId, string? Authority, string Scope);

/// <summary>Self inspection at an admitted destination.</summary>
public sealed record CloudShellCaller(CloudShellConnectionIdentity Identity, string? DisplayName);
