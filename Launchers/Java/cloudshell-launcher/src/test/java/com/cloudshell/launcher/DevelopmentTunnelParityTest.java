package com.cloudshell.launcher;

public final class DevelopmentTunnelParityTest {
    public static void main(String[] args) {
        var command = CloudShellLauncher.buildHostRunCommand(new CloudShellLauncherOptions()
            .withHostProject(java.nio.file.Path.of("/host/app.csproj"))
            .withHostSettingsPath(java.nio.file.Path.of("/settings/remote.json")), "http://localhost:5000");
        if (!command.arguments().contains("--CloudShell:HostSettingsPath")) throw new AssertionError("Missing host settings");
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
        var configured = provider.withReservedUrl("my-shell.euw").withPublicAccess().withRestrictedAccess().toJson(0);
        if (!configured.contains("\"urlMode\":\"reserved\"") || !configured.contains("\"access\":\"restricted\""))
            throw new AssertionError("Tunnel choices lost");
        provider.withTemporaryUrl();
        if (!provider.withAnonymousAccess().toJson(0).contains("\"allowAnonymous\":true"))
            throw new AssertionError("Anonymous access was not enabled");
    }
}
