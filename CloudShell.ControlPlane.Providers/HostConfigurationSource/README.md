# Host Configuration Source Built-in Provider

## Overview

- Resource type: `configuration.host`
- Provider id: `host-configuration`
- Purpose: declares a host configuration source that can be inspected without placing host configuration values directly in the graph.

## Ported

- Configuration class/type defaults.
- Source and read-only entry-count attributes.
- Inspect operation with an injected provider-owned inspector seam.
- Typed wrapper plus Resource Manager bridge projection and execution.
- Manual `ResourceGraphBuilder.AddHostConfigurationSource(...)`
  builder for code-first host configuration source definition authoring.
- ApplicationTopology sample coverage declares
  `configuration.host:application-topology-host-settings` as host
  configuration source metadata. The sample verifies Resource Manager
  projection, `configuration.kind`, `configuration.source`, provider-managed
  `configuration.entries.count`, and the `configuration.host.inspect` action
  shape without exposing host configuration values in graph state.

## Runtime

Hosts can register approved sources with
`AddHostConfigurationInspectionSource(name, configurationOrSection)`. Inspect
counts current entries without returning keys or values and projects the last
successful count into Resource Manager metadata. The standard development host
registers `host`. See [runtime adapter contract](../../docs/resource-model-providers.md#host-infrastructure-runtime-adapters).

## Remaining

Value retrieval and editing are deliberately outside this provider: the graph
must not become a host-configuration value store. Use Configuration Store for
resource-owned editable configuration.
