package cloudshell

import (
	"regexp"
	"strings"
)

type EndpointReference struct {
	Resource     ResourceReference `json:"resource"`
	EndpointName string            `json:"endpointName"`
}

type EndpointExposureHandle struct {
	Target    EndpointReference `json:"target"`
	Network   ResourceReference `json:"network"`
	MappingID string            `json:"mappingId"`
}

type endpointDiscoveryReference struct {
	Alias string `json:"alias"`
	EndpointExposureHandle
}

var discoveryAliasPattern = regexp.MustCompile(`^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?$`)

func (r *GoAppResource) WithEndpointReference(exposure EndpointExposureHandle, alias string) *GoAppResource {
	if !discoveryAliasPattern.MatchString(alias) || strings.Contains(alias, "--") {
		panic("discovery aliases use ASCII letters, digits, and single hyphens (maximum 63 characters)")
	}
	for _, existing := range r.endpointReferences {
		if strings.EqualFold(existing.Alias, alias) {
			panic("discovery alias is already configured")
		}
	}
	r.endpointReferences = append(r.endpointReferences, endpointDiscoveryReference{alias, exposure})
	return r
}

type DevTunnelResource struct {
	baseResource
	allowAnonymous bool
	urlMode        string
	reservationID  string
	access         string
}

func (a *App) AddDevTunnels(name string) *DevTunnelResource {
	resource := &DevTunnelResource{baseResource: newBaseResource(name, "cloudshell.networking.devTunnel", "cloudshell.dev-tunnels")}
	a.Add(resource)
	return resource
}

func (r *DevTunnelResource) WithResourceID(id string) *DevTunnelResource {
	r.withResourceID(id)
	return r
}
func (r *DevTunnelResource) WithAnonymousAccess(enabled bool) *DevTunnelResource {
	r.allowAnonymous = enabled
	if enabled {
		r.access = "public"
	} else {
		r.access = "restricted"
	}
	return r
}
func (r *DevTunnelResource) WithTemporaryURL() *DevTunnelResource {
	r.urlMode = "temporary"
	r.reservationID = ""
	return r
}
func (r *DevTunnelResource) WithReservedURL(id string) *DevTunnelResource {
	if !regexp.MustCompile(`^[A-Za-z0-9][A-Za-z0-9.-]{0,199}$`).MatchString(id) {
		panic("invalid reservation ID")
	}
	r.urlMode = "reserved"
	r.reservationID = id
	return r
}
func (r *DevTunnelResource) WithRestrictedAccess() *DevTunnelResource {
	r.access = "restricted"
	return r
}
func (r *DevTunnelResource) WithPublicAccess() *DevTunnelResource { r.access = "public"; return r }
func (r *DevTunnelResource) build() map[string]any {
	document := r.commonDocument()
	document["devTunnel"] = map[string]any{"allowAnonymous": r.allowAnonymous}
	mode, access := r.urlMode, r.access
	if mode == "" {
		mode = "temporary"
	}
	if access == "" {
		access = "restricted"
	}
	document["tunnel"] = map[string]any{"urlMode": mode, "reservationId": r.reservationID, "access": access}
	return document
}

type VirtualNetworkResource struct {
	baseResource
	endpoints           []map[string]any
	mappings            []map[string]any
	mappingDependencies map[string]bool
}

func (a *App) AddVirtualNetwork(name string) *VirtualNetworkResource {
	resource := &VirtualNetworkResource{baseResource: newBaseResource(name, "cloudshell.virtualNetwork", "cloudshell.network"), mappingDependencies: map[string]bool{}}
	a.Add(resource)
	return resource
}

func (r *VirtualNetworkResource) WithResourceID(id string) *VirtualNetworkResource {
	r.withResourceID(id)
	return r
}
func (r *VirtualNetworkResource) ExposeEndpoint(name string, target ResourceHandle, endpointName string, provider ResourceHandle) EndpointExposureHandle {
	name = requireNotBlank(name, "exposure name")
	endpointName = requireNotBlank(endpointName, "target endpoint name")
	requireNotNil(target, "target")
	requireNotNil(provider, "provider")
	network := reference(r, RelationshipReference)
	endpoint := EndpointReference{reference(target, RelationshipReference), endpointName}
	mappingID := r.ResourceID() + ":exposure:" + name
	endpoints := make([]map[string]any, 0, len(r.endpoints)+1)
	for _, item := range r.endpoints {
		if item["name"] != name {
			endpoints = append(endpoints, item)
		}
	}
	r.endpoints = append(endpoints, map[string]any{"name": name, "protocol": "https", "exposure": "Public"})
	mappings := make([]map[string]any, 0, len(r.mappings)+1)
	for _, item := range r.mappings {
		if item["id"] != mappingID {
			mappings = append(mappings, item)
		}
	}
	r.mappings = append(mappings, map[string]any{"id": mappingID, "name": name,
		"source": EndpointReference{network, name}, "target": endpoint, "network": network, "provider": reference(provider, RelationshipReference)})
	for _, resource := range []ResourceHandle{target, provider} {
		if !r.mappingDependencies[resource.ResourceID()] {
			r.dependsOnResource(resource)
			r.mappingDependencies[resource.ResourceID()] = true
		}
	}
	return EndpointExposureHandle{endpoint, network, mappingID}
}

func (r *VirtualNetworkResource) build() map[string]any {
	document := r.commonDocument()
	document["network"] = map[string]any{"endpoints": r.endpoints, "endpointMappings": r.mappings}
	return document
}
