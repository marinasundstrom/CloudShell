namespace CloudShell.Abstractions.ResourceManager;

/// <summary>Reads work counts from a source resource while its consumers may be asleep.</summary>
public interface IResourceScalingDemandProvider
{
    bool CanRead(Resource source);

    /// <summary>Returns null when demand is unknown. A selector identifies a queue or other work stream.</summary>
    Task<ResourceScalingDemand?> ReadAsync(Resource source, string selector, CancellationToken cancellationToken);
}

public sealed record ResourceScalingDemand(long Pending, long InProgress);
