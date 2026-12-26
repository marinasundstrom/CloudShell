package com.cloudshell.launcher;

import static com.cloudshell.launcher.JsonSupport.json;
import static com.cloudshell.launcher.JsonSupport.line;
import static com.cloudshell.launcher.JsonSupport.property;

public final class BlobContainerResource extends ResourceBuilder<BlobContainerResource> {
    private final String endpoint;

    BlobContainerResource(String name, String endpoint) {
        super(name, "cloudshell.blob-container", "cloudshell.blob-container");
        this.endpoint = endpoint;
    }

    @Override
    protected BlobContainerResource self() {
        return this;
    }

    @Override
    String toJson(int indent) {
        StringBuilder builder = new StringBuilder();
        line(builder, indent, "{");
        appendCommon(builder, indent + 1);
        property(builder, indent + 1, "endpoint", json(endpoint), false);
        line(builder, indent, "}");
        return builder.toString();
    }
}
