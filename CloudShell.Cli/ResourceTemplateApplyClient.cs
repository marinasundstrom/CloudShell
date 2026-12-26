using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Client;
using CloudShell.ResourceModel;

namespace CloudShell.Cli;

internal static class ResourceTemplateApplyClient
{
    public static async Task<ResourceTemplateApplyResult> ApplyAsync(
        ControlPlaneTarget controlPlaneUrl,
        string templatePath,
        ResourceDefinitionApplyMode mode,
        string? bearerToken,
        CancellationToken cancellationToken,
        string? reviewToken = null)
    {
        using var client = await ControlPlaneClientFactory.CreateAsync(
            controlPlaneUrl,
            bearerToken,
            cancellationToken);
        var schemaCatalog = await client.ControlPlane
            .GetResourceDefinitionSchemaCatalogAsync(cancellationToken);
        var template = await ReadTemplateAsync(
            templatePath,
            schemaCatalog.CreateSerializerOptions(),
            cancellationToken);
        return await client.ControlPlane.ApplyResourceTemplateAsync(
            new ResourceTemplateApplyRequest(template, mode) { ReviewToken = reviewToken, ObserveRevisions = true },
            cancellationToken);
    }

    public static async Task<ResourceTemplatePreview> PreviewAsync(
        ControlPlaneTarget target, TemplateApplyCommand command, CancellationToken cancellationToken)
    {
        using var client = await ControlPlaneClientFactory.CreateAsync(target, command.BearerToken, cancellationToken);
        var catalog = await client.ControlPlane.GetResourceDefinitionSchemaCatalogAsync(cancellationToken);
        var template = await ReadTemplateAsync(command.TemplatePath, catalog.CreateSerializerOptions(), cancellationToken);
        return await client.ControlPlane.PreviewResourceTemplateAsync(new(template, command.Mode), cancellationToken);
    }

    private static async Task<ResourceTemplate> ReadTemplateAsync(
        string templatePath,
        ResourceTemplateSerializerOptions serializerOptions,
        CancellationToken cancellationToken)
    {
        var fullPath = Path.GetFullPath(templatePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"The resource template '{fullPath}' does not exist.", fullPath);
        }

        var document = await File.ReadAllTextAsync(fullPath, cancellationToken);
        return ResourceTemplateSerializer.DeserializeTemplate(
            document,
            ResourceTemplateSerializer.GetFormatFromFilePath(fullPath),
            serializerOptions);
    }
}
