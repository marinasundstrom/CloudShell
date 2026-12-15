namespace CloudShell.ControlPlane.Providers;

/// <summary>Desired URL and access policy; an address is observed only after activation.</summary>
public sealed record EndpointTunnelConfiguration(string UrlMode = "temporary", string? ReservationId = null, string Access = "restricted")
{
    public string? Validate() => UrlMode is not ("temporary" or "reserved")
        ? "Choose a temporary or reserved URL."
        : Access is not ("restricted" or "public") ? "Choose restricted or public access."
        : UrlMode == "reserved" && (string.IsNullOrWhiteSpace(ReservationId) ||
            ReservationId.Length > 200 || !char.IsAsciiLetterOrDigit(ReservationId[0]) || !ReservationId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.'))
            ? "A reserved URL requires a provider reservation ID containing letters, digits, hyphens or dots."
        : UrlMode == "temporary" && !string.IsNullOrEmpty(ReservationId)
            ? "A temporary URL cannot specify a reservation ID." : null;

    public static EndpointTunnelConfiguration FromAttributes(IReadOnlyDictionary<string, string> attributes)
    {
        attributes.TryGetValue("tunnel.urlMode", out var mode);
        attributes.TryGetValue("tunnel.reservationId", out var reservation);
        attributes.TryGetValue("tunnel.access", out var access);
        if (access is null && attributes.TryGetValue("devTunnel.allowAnonymous", out var legacy) &&
            bool.TryParse(legacy, out var anonymous) && anonymous) access = "public";
        return new(mode ?? "temporary", string.IsNullOrEmpty(reservation) ? null : reservation, access ?? "restricted");
    }
}
