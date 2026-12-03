package com.cloudshell.launcher;

public final class DevelopmentTunnelParityTest {
    public static void main(String[] args) {
        var app = CloudShellApp.create("tunnel-parity");
        var provider = app.addDevTunnels("sharing");
        var network = app.addVirtualNetwork("remote-access");
        var website = app.addJavaApp("website", ".", "website.jar").withResourceId("app:website");
        var exposure = network.exposeEndpoint("website-public", website, "http", provider);
        var consumer = app.addJavaApp("consumer", ".", "consumer.jar").withEndpointReference(exposure, "remote-website");
        for (String alias : new String[] { "REMOTE-WEBSITE", "bad__alias" }) {
            try {
                consumer.withEndpointReference(exposure, alias);
                throw new AssertionError("Invalid/duplicate alias accepted");
            } catch (IllegalArgumentException expected) { }
        }
        network.exposeEndpoint("website-public", website, "http", provider);
        System.out.print(app.toJson());
        if (!provider.withAnonymousAccess().toJson(0).contains("\"allowAnonymous\":true"))
            throw new AssertionError("Anonymous access was not enabled");
    }
}
