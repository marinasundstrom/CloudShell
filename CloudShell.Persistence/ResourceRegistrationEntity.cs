namespace CloudShell.Persistence;

internal sealed class ResourceRegistrationEntity
{
    public required string ResourceId { get; set; }

    public required string ProviderId { get; set; }

    public string? ResourceGroupId { get; set; }

    public DateTimeOffset RegisteredAt { get; set; }

    public string DependsOnJson { get; set; } = "[]";

    public bool? DesiredRunning { get; set; }

    public string? TagsJson { get; set; }

    public string? IdentityJson { get; set; }
}
