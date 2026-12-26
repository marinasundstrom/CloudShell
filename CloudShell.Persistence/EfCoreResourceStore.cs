using CloudShell.Abstractions.ResourceManager;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace CloudShell.Persistence;

public sealed class EfCoreResourceStore(
    IDbContextFactory<CloudShellDbContext> contextFactory,
    ResourceDeclarationStore? declarations = null) :
    IResourceRuntimeIntentStore,
    IResourceRegistrationStore,
    IResourceGroupStore
{
    public IReadOnlyList<ResourceRuntimeIntent> GetIntents()
    {
        using var context = contextFactory.CreateDbContext();
        return context.ResourceRegistrations.AsNoTracking()
            .Where(item => item.DesiredRunning != null)
            .Select(item => new ResourceRuntimeIntent(item.ResourceId, item.DesiredRunning!.Value)).ToArray();
    }

    public async Task SetIntentAsync(string resourceId, bool shouldRun, CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var registration = await context.ResourceRegistrations.SingleOrDefaultAsync(item => item.ResourceId == resourceId, cancellationToken);
        if (registration is null) return;
        registration.DesiredRunning = shouldRun;
        await context.SaveChangesAsync(cancellationToken);
    }

    public IReadOnlyList<ResourceRegistration> GetRegistrations()
    {
        using var context = contextFactory.CreateDbContext();

        return context.ResourceRegistrations
            .AsNoTracking()
            .OrderBy(registration => registration.RegisteredAt)
            .Select(registration => new ResourceRegistration(
                registration.ResourceId,
                registration.ProviderId,
                registration.ResourceGroupId,
                registration.RegisteredAt,
                DeserializeDependencies(registration.DependsOnJson),
                DeserializeIdentity(registration.IdentityJson), DeserializeTags(registration.TagsJson)))
            .ToArray();
    }

    public ResourceRegistration? GetRegistration(string resourceId)
    {
        using var context = contextFactory.CreateDbContext();
        var registration = context.ResourceRegistrations
            .AsNoTracking()
            .SingleOrDefault(item => item.ResourceId == resourceId);

        return registration is null
            ? null
            : new ResourceRegistration(
                registration.ResourceId,
                registration.ProviderId,
                registration.ResourceGroupId,
                registration.RegisteredAt,
                DeserializeDependencies(registration.DependsOnJson),
                DeserializeIdentity(registration.IdentityJson), DeserializeTags(registration.TagsJson));
    }

    public async Task RegisterAsync(
        string providerId,
        string resourceId,
        string? resourceGroupId = null,
        IReadOnlyList<string>? dependsOn = null,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var registration = await context.ResourceRegistrations
            .SingleOrDefaultAsync(item => item.ResourceId == resourceId, cancellationToken);

        if (registration is null)
        {
            context.ResourceRegistrations.Add(new ResourceRegistrationEntity
            {
                ResourceId = resourceId,
                ProviderId = providerId,
                ResourceGroupId = await ResolveGroupIdAsync(context, resourceGroupId, cancellationToken),
                RegisteredAt = DateTimeOffset.UtcNow,
                DependsOnJson = SerializeDependencies(dependsOn ?? [])
            });
        }
        else
        {
            registration.ProviderId = providerId;
            registration.ResourceGroupId = await ResolveGroupIdAsync(context, resourceGroupId, cancellationToken);
            if (dependsOn is not null)
            {
                registration.DependsOnJson = SerializeDependencies(dependsOn);
            }
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var registration = await context.ResourceRegistrations
            .SingleOrDefaultAsync(item => item.ResourceId == resourceId, cancellationToken);

        if (registration is null)
        {
            return;
        }

        context.ResourceRegistrations.Remove(registration);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task AssignToGroupAsync(
        string resourceId,
        string? resourceGroupId,
        IReadOnlyList<string>? dependsOn = null,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var registration = await context.ResourceRegistrations
            .SingleOrDefaultAsync(item => item.ResourceId == resourceId, cancellationToken)
            ?? throw new InvalidOperationException($"Resource '{resourceId}' is not registered.");

        registration.ResourceGroupId = await ResolveGroupIdAsync(context, resourceGroupId, cancellationToken);
        if (dependsOn is not null)
        {
            registration.DependsOnJson = SerializeDependencies(dependsOn);
        }
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SetDependenciesAsync(
        string resourceId,
        IReadOnlyList<string> dependsOn,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var registration = await context.ResourceRegistrations
            .SingleOrDefaultAsync(item => item.ResourceId == resourceId, cancellationToken)
            ?? throw new InvalidOperationException($"Resource '{resourceId}' is not registered.");

        registration.DependsOnJson = SerializeDependencies(dependsOn);
        await context.SaveChangesAsync(cancellationToken);
    }

    private static IReadOnlyDictionary<string, string>? DeserializeTags(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(json);

    public async Task SetTagsAsync(string resourceId, IReadOnlyDictionary<string, string> tags, CancellationToken cancellationToken = default)
    {
        var validated = ResourceTags.Validate(tags);
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var registration = await context.ResourceRegistrations.SingleAsync(item => item.ResourceId == resourceId, cancellationToken);
        registration.TagsJson = JsonSerializer.Serialize(validated);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SetIdentityAsync(
        string resourceId,
        ResourceIdentityBinding? identity,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var registration = await context.ResourceRegistrations
            .SingleOrDefaultAsync(item => item.ResourceId == resourceId, cancellationToken)
            ?? throw new InvalidOperationException($"Resource '{resourceId}' is not registered.");

        registration.IdentityJson = SerializeIdentity(identity);
        await context.SaveChangesAsync(cancellationToken);
    }

    public IReadOnlyList<ResourceGroup> GetResourceGroups()
    {
        using var context = contextFactory.CreateDbContext();
        var registrations = context.ResourceRegistrations
            .AsNoTracking()
            .Where(registration => registration.ResourceGroupId != null)
            .ToArray()
            .GroupBy(registration => registration.ResourceGroupId!)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group.Select(item => item.ResourceId).ToArray());

        return context.ResourceGroups
            .AsNoTracking()
            .OrderBy(group => group.Name)
            .ToArray()
            .Select(group => new ResourceGroup(
                group.Id,
                group.Name,
                group.Description,
                registrations.GetValueOrDefault(group.Id) ?? []))
            .ToArray();
    }

    public ResourceGroup? GetGroupForResource(string resourceId)
    {
        using var context = contextFactory.CreateDbContext();
        var registration = context.ResourceRegistrations
            .AsNoTracking()
            .SingleOrDefault(item => item.ResourceId == resourceId);

        if (registration?.ResourceGroupId is null)
        {
            return null;
        }

        var group = context.ResourceGroups
            .AsNoTracking()
            .SingleOrDefault(item => item.Id == registration.ResourceGroupId);

        if (group is null)
        {
            return null;
        }

        var resourceIds = context.ResourceRegistrations
            .AsNoTracking()
            .Where(item => item.ResourceGroupId == group.Id)
            .Select(item => item.ResourceId)
            .ToArray();

        return new ResourceGroup(group.Id, group.Name, group.Description, resourceIds);
    }

    public async Task<ResourceGroup> CreateAsync(
        string name,
        string description,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var group = new ResourceGroupEntity
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name.Trim(),
            Description = description.Trim(),
            CreatedAt = DateTimeOffset.UtcNow
        };

        context.ResourceGroups.Add(group);
        await context.SaveChangesAsync(cancellationToken);

        return new ResourceGroup(group.Id, group.Name, group.Description, []);
    }

    private async Task<string?> ResolveGroupIdAsync(CloudShellDbContext context, string? groupId, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(groupId)) return null;
        var declared = declarations?.GetResourceGroups().FirstOrDefault(group =>
            string.Equals(group.Id, groupId, StringComparison.OrdinalIgnoreCase));
        if (declared is null) return groupId;

        // A persisted member needs a durable parent. Save both together without replacing existing group metadata.
        if (!await context.ResourceGroups.AnyAsync(group => group.Id == declared.Id, token))
            context.ResourceGroups.Add(new ResourceGroupEntity
            {
                Id = declared.Id,
                Name = declared.Name,
                Description = declared.Description,
                CreatedAt = DateTimeOffset.UtcNow
            });
        return declared.Id;
    }

    private static string SerializeDependencies(IReadOnlyList<string> dependsOn) =>
        JsonSerializer.Serialize(NormalizeDependencies(dependsOn));

    private static IReadOnlyList<string> DeserializeDependencies(string? dependsOnJson)
    {
        if (string.IsNullOrWhiteSpace(dependsOnJson))
        {
            return [];
        }

        return NormalizeDependencies(
            JsonSerializer.Deserialize<IReadOnlyList<string>>(dependsOnJson) ?? []);
    }

    private static string? SerializeIdentity(ResourceIdentityBinding? identity) =>
        identity is null ? null : JsonSerializer.Serialize(identity);

    private static ResourceIdentityBinding? DeserializeIdentity(string? identityJson) =>
        string.IsNullOrWhiteSpace(identityJson)
            ? null
            : JsonSerializer.Deserialize<ResourceIdentityBinding>(identityJson);

    private static IReadOnlyList<string> NormalizeDependencies(IReadOnlyList<string> dependsOn) =>
        dependsOn
            .Where(dependency => !string.IsNullOrWhiteSpace(dependency))
            .Select(dependency => dependency.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
}
