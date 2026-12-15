using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Providers.UI.ContainerApplication.Pages;

internal static class ContainerDeploymentSelection
{
    // A successful deployment may have since been superseded by another revision.
    public static ResourceDeploymentRecord? Active(IReadOnlyList<ResourceDeploymentRecord> records) =>
        records.FirstOrDefault(record => record.EnvironmentRevisionStatus == ResourceOrchestratorRevisionStatus.Active) ??
        records.FirstOrDefault(record => record.EnvironmentRevisionStatus is null &&
            record.Status == ResourceOrchestratorDeploymentStatus.Active);
}
