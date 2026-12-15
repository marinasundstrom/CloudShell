using CloudShell.Abstractions.Extensions;
using CloudShell.ResourceHost.Pages;
using CloudShell.Hosting.ResourceManager;
using CoreShell;
using CoreShell.Blazor;

namespace CloudShell.ResourceHost;

public sealed class SampleResourceControlPlaneExtension : ICloudShellExtension
{
    public CloudShellExtensionManifest Manifest => new(
        "sample.resources",
        "Sample Resources",
        "A resource provider extension hosted with the CloudShell control plane.",
        "0.1.0",
        ["sample.resources"],
        ["resource-manager.resources"]);

    public void Configure(ICloudShellExtensionBuilder builder)
    {
        builder
            .AddResourceProvider<SampleResourceProvider>();
    }
}

public sealed class SampleResourceManagerUiExtension : ICloudShellExtension
{
    internal static readonly CoreShellSectionId DetailsPane = CoreShellSectionId.Create(OperationsWorkspaceIds.Panes, "sample-details");

    public CloudShellExtensionManifest Manifest => new(
        "sample.resources.ui",
        "Sample Resources UI",
        "Resource Manager UI integration for the sample resource provider.",
        "0.1.0",
        ["sample.resources.ui"],
        ["resource-manager.resources"]);

    public void Configure(ICloudShellExtensionBuilder builder)
    {
        builder.AddCoreShellModule(CoreShellModuleId.Create("sample.operations"), module =>
        {
            module.ExtendSections(OperationsWorkspaceIds.Page, OperationsWorkspaceIds.Widgets)
                .AddSection<SampleOperationsSummary>(CoreShellSectionId.Create(OperationsWorkspaceIds.Widgets, "sample-summary"),
                    "Sample service", 25, new Dictionary<string, string>
                    {
                        [OperationsWorkspaceIds.Icon] = "runtime",
                        [OperationsWorkspaceIds.Scope] = "resource",
                        [OperationsWorkspaceIds.ResourceType] = "sample-service",
                        [OperationsWorkspaceIds.DefaultWidget] = "true"
                    });
            module.ExtendSections(OperationsWorkspaceIds.Page, OperationsWorkspaceIds.Panes)
                .AddSection<SampleServiceDetails>(DetailsPane,
                    "Service details", 20, new Dictionary<string, string>
                    {
                        [OperationsWorkspaceIds.Icon] = "runtime",
                        [OperationsWorkspaceIds.Scope] = "resource",
                        [OperationsWorkspaceIds.ResourceType] = "sample-service"
                    });
        });

        builder.AddResourceType<RegisterSampleResource>("sample-sql", "Sample SQL server", "Simulated design preview resource.", "database", 10);
        builder.AddResourceType<RegisterSampleResource>("sample-database", "Sample database", "Simulated design preview resource.", "database", 11);
        builder.AddResourceType<RegisterSampleResource>("sample-broker", "Sample message broker", "Simulated design preview resource.", "server", 12);
        builder.AddResourceType<RegisterSampleResource>("sample-queue", "Sample queue", "Simulated design preview resource.", "resource", 13);

        builder
            .AddResourceType<RegisterSampleResource>(
                "sample-service",
                "Sample service",
                "A static sample resource surfaced by a CloudShell resource provider.",
                "server",
                5);
    }
}
