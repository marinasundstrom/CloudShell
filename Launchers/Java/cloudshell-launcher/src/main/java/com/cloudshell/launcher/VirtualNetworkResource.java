package com.cloudshell.launcher;

import static com.cloudshell.launcher.JsonSupport.json;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

public final class VirtualNetworkResource extends ResourceBuilder<VirtualNetworkResource> {
    private record Mapping(String name, EndpointExposureHandle exposure, String providerId) { }
    private final List<Mapping> mappings = new ArrayList<>();
    private final Set<String> mappingDependencies = new HashSet<>();
    VirtualNetworkResource(String name) { super(name, "cloudshell.virtualNetwork", "cloudshell.network"); }
    @Override protected VirtualNetworkResource self() { return this; }

    public EndpointExposureHandle exposeEndpoint(String name, ResourceBuilder<?> target, String endpointName, ResourceBuilder<?> provider) {
        if (name == null || name.isBlank() || endpointName == null || endpointName.isBlank())
            throw new IllegalArgumentException("Exposure and endpoint names are required.");
        name = name.trim();
        var exposure = new EndpointExposureHandle(target.resourceId(), endpointName.trim(), resourceId(), resourceId() + ":exposure:" + name);
        mappings.removeIf(mapping -> mapping.exposure().mappingId().equals(exposure.mappingId()));
        mappings.add(new Mapping(name, exposure, provider.resourceId()));
        for (var resource : List.of(target, provider))
            if (mappingDependencies.add(resource.resourceId())) dependsOn(resource);
        return exposure;
    }

    @Override String toJson(int indent) {
        var endpoints = new ArrayList<String>();
        var definitions = new ArrayList<String>();
        for (var mapping : mappings) {
            var exposure = mapping.exposure();
            String network = EndpointExposureHandle.reference(exposure.networkResourceId());
            endpoints.add("{\"name\":" + json(mapping.name()) + ",\"protocol\":\"https\",\"exposure\":\"Public\"}");
            definitions.add("{\"id\":" + json(exposure.mappingId()) + ",\"name\":" + json(mapping.name())
                + ",\"source\":{\"resource\":" + network + ",\"endpointName\":" + json(mapping.name()) + "}"
                + ",\"target\":" + exposure.targetJson() + ",\"network\":" + network
                + ",\"provider\":" + EndpointExposureHandle.reference(mapping.providerId()) + "}");
        }
        var builder = new StringBuilder();
        JsonSupport.line(builder, indent, "{");
        appendCommon(builder, indent + 1);
        JsonSupport.property(builder, indent + 1, "network", "{\"endpoints\":[" + String.join(",", endpoints)
            + "],\"endpointMappings\":[" + String.join(",", definitions) + "]}", false);
        JsonSupport.line(builder, indent, "}");
        return builder.toString();
    }
}
