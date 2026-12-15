package com.cloudshell.launcher;

import static com.cloudshell.launcher.JsonSupport.json;

/** A stable selection of one public mapping, independent of its observed URL. */
public record EndpointExposureHandle(String targetResourceId, String endpointName, String networkResourceId, String mappingId) {
    static String reference(String resourceId) {
        return "{\"resourceId\":" + json(resourceId) + ",\"relationship\":\"reference\",\"addressingMode\":\"resourceId\"}";
    }

    String targetJson() {
        return "{\"resource\":" + reference(targetResourceId) + ",\"endpointName\":" + json(endpointName) + "}";
    }

    String discoveryJson(String alias) {
        return "{\"alias\":" + json(alias) + ",\"target\":" + targetJson()
            + ",\"network\":" + reference(networkResourceId) + ",\"mappingId\":" + json(mappingId) + "}";
    }
}
