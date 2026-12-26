namespace CloudShell.Abstractions.ResourceManager;

public sealed record ResourceDeploymentRevision(
    string ResourceId,
    string DesiredRevision,
    string? ServingRevision,
    bool? Ready,
    string? DesiredRevisionId = null,
    string? ServingRevisionId = null);

public interface IResourceDeploymentRevisionProvider
{
    Task<ResourceDeploymentRevision?> ObserveAsync(string resourceId, CancellationToken cancellationToken);
}
