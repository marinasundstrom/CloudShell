package com.cloudshell.launcher;

public final class DevTunnelResource extends ResourceBuilder<DevTunnelResource> {
    private boolean allowAnonymous;
    private String urlMode = "temporary", reservationId = "", access = "restricted";
    public DevTunnelResource withTemporaryUrl() { urlMode = "temporary"; reservationId = ""; return this; }
    public DevTunnelResource withReservedUrl(String id) {
        if (id == null || !id.matches("[A-Za-z0-9][A-Za-z0-9.-]{0,199}")) throw new IllegalArgumentException("Invalid reservation ID.");
        urlMode = "reserved"; reservationId = id; return this;
    }
    public DevTunnelResource withRestrictedAccess() { access = "restricted"; return this; }
    public DevTunnelResource withPublicAccess() { access = "public"; return this; }
    DevTunnelResource(String name) { super(name, "cloudshell.networking.devTunnel", "cloudshell.dev-tunnels"); }
    public DevTunnelResource withAnonymousAccess() { return withAnonymousAccess(true); }
    public DevTunnelResource withAnonymousAccess(boolean enabled) { allowAnonymous = enabled; access = enabled ? "public" : "restricted"; return this; }
    @Override protected DevTunnelResource self() { return this; }
    @Override String toJson(int indent) {
        StringBuilder builder = new StringBuilder();
        JsonSupport.line(builder, indent, "{");
        appendCommon(builder, indent + 1);
        JsonSupport.property(builder, indent + 1, "tunnel", "{\"urlMode\":\"" + urlMode + "\",\"reservationId\":\"" + reservationId + "\",\"access\":\"" + access + "\"}", true);
        JsonSupport.property(builder, indent + 1, "devTunnel", "{\"allowAnonymous\":" + allowAnonymous + "}", false);
        JsonSupport.line(builder, indent, "}");
        return builder.toString();
    }
}
