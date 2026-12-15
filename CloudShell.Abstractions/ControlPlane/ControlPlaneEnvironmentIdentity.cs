namespace CloudShell.Abstractions.ControlPlane;

/// <summary>Destination-local identifiers returned after environment admission.</summary>
public sealed record ControlPlaneEnvironmentIdentity(string TenantId, string EnvironmentId);
