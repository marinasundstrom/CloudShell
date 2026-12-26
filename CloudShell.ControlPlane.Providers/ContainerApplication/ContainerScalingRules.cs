using A = CloudShell.ControlPlane.Providers.ContainerApplicationResourceTypeProvider.Attributes;

namespace CloudShell.ControlPlane.Providers;

public sealed record ContainerScalingRules(
    int MinReplicas = 0, int MaxReplicas = 10, int IdleSeconds = 60,
    int RequestsPerReplica = 0, int MessagesPerReplica = 0,
    string SourceResourceId = "", string SourceSelector = "")
{
    public Dictionary<ResourceAttributeId, ResourceAttributeValue> ToAttributes() => new()
    {
        [A.ScalingEnabled] = true, [A.MinReplicas] = MinReplicas, [A.MaxReplicas] = MaxReplicas,
        [A.IdleSeconds] = IdleSeconds, [A.RequestsPerReplica] = RequestsPerReplica,
        [A.MessagesPerReplica] = MessagesPerReplica, [A.SourceResourceId] = SourceResourceId, [A.SourceSelector] = SourceSelector
    };

    public static ContainerScalingRules? Read(Func<ResourceAttributeId, string?> get)
    {
        if (!bool.TryParse(get(A.ScalingEnabled), out var enabled) || !enabled) return null;
        int Number(ResourceAttributeId id, int fallback) =>
            get(id) is not { } raw ? fallback : int.TryParse(raw, out var value) ? value : -1;
        return new(Number(A.MinReplicas, 0), Number(A.MaxReplicas, 10), Number(A.IdleSeconds, 60),
            Number(A.RequestsPerReplica, 0), Number(A.MessagesPerReplica, 0),
            get(A.SourceResourceId) ?? "", get(A.SourceSelector) ?? "");
    }

    internal static void Validate(Func<ResourceAttributeId, string?> get, List<ResourceDefinitionDiagnostic> diagnostics)
    {
        if (Read(get) is not { } rules) return;
        var error = rules.ValidationError ?? (int.TryParse(get(A.ContainerReplicas), out var count) && count != 1
            ? "Set the fixed replica count to one before enabling scaling rules." : null);
        if (error is not null)
            diagnostics.Add(ResourceDefinitionDiagnostic.Error("application.container.scalingInvalid", error, A.ScalingEnabled));
    }

    public string? ValidationError
    {
        get
        {
            if (MinReplicas < 0) return "Minimum replicas must be zero or greater.";
            if (MaxReplicas < 1 || MaxReplicas < MinReplicas)
                return "Maximum replicas must be at least one and at least the minimum.";
            if (IdleSeconds < 1) return "The scale-down delay must be at least one second.";
            if (RequestsPerReplica < 0 || MessagesPerReplica < 0 || (RequestsPerReplica == 0 && MessagesPerReplica == 0))
                return "Choose a positive request or message target per replica.";
            if (MessagesPerReplica > 0 && (string.IsNullOrWhiteSpace(SourceResourceId) || string.IsNullOrWhiteSpace(SourceSelector)))
                return "Choose a source resource and work stream for message scaling.";
            return null;
        }
    }

    internal int Desired(int requests, long messages)
    {
        static long Needed(long count, int target) => count <= 0 || target == 0 ? 0 : 1 + (count - 1) / target;
        return (int)Math.Clamp(Math.Max(Needed(requests, RequestsPerReplica), Needed(messages, MessagesPerReplica)), MinReplicas, MaxReplicas);
    }
}
