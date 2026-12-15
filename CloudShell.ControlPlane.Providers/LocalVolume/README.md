# Local Volume Built-in Provider

## Overview

- Resource type: `storage.volume`
- Provider id: `storage.localVolume`
- Purpose: declares a simple local volume resource in the Resource Graph.

## Ported

- Storage class/type defaults.
- Medium validation.
- Provision operation with an injected provider-owned provisioner seam.
- Typed wrapper plus apply planning and Resource Manager bridge projection.
- Manual `ResourceGraphBuilder.AddLocalVolume(...)` builder for
  code-first local volume definition authoring.

## Runtime

Hosts can opt into `AddDirectoryLocalVolumeProvisioner(absoluteRoot)` for real,
idempotent directory provisioning. The standard local development host enables
this under its data directory. See [runtime adapter contract](../../docs/resource-model-providers.md#host-infrastructure-runtime-adapters)
for path safety, persistence and host registration.

## Remaining

- Usage tracking, quotas, health and monitoring.
- Remote-host attachments and enforcing read-only process adapters. Local container
  apps, SQL Server, RabbitMQ and opt-in writable executable-process attachments
  can use these provisioned directories.
- Automated cleanup and backup policy. Provision never deletes existing data.

The main storage-backed sample paths still use `cloudshell.volume` with runtime
handler materialization; this simple local-volume type does not replace it.
