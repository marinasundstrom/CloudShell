package com.cloudshell.launcher;

public final class DevTunnelResource extends ResourceBuilder<DevTunnelResource> {
    private boolean allowAnonymous;
    DevTunnelResource(String name) { super(name, "cloudshell.networking.devTunnel", "cloudshell.dev-tunnels"); }
    public DevTunnelResource withAnonymousAccess() { return withAnonymousAccess(true); }
    public DevTunnelResource withAnonymousAccess(boolean enabled) { allowAnonymous = enabled; return this; }
    @Override protected DevTunnelResource self() { return this; }
    @Override String toJson(int indent) {
        StringBuilder builder = new StringBuilder();
        JsonSupport.line(builder, indent, "{");
        appendCommon(builder, indent + 1);
        JsonSupport.property(builder, indent + 1, "devTunnel", "{\"allowAnonymous\":" + allowAnonymous + "}", false);
        JsonSupport.line(builder, indent, "}");
        return builder.toString();
    }
}
