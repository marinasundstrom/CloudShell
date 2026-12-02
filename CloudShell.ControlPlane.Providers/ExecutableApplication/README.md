# Executable Application Built-in Provider

## Overview

- Resource type: `application.executable`
- Provider id: `applications.executable`
- Purpose: declares a local executable application resource in the Resource Graph.

## Ported

- Type and class defaults.
- Executable path validation and command configuration.
- Shared volume-consumer capability.
- Provider-declared default console log source.
- Type-level runtime monitoring support.
- Start/Stop/Restart operations with an injected provider-owned process runtime controller
  that honors configured arguments and working directory.
- Typed wrapper plus Resource Manager bridge projection, execution, and
  process monitoring snapshots.
- Manual `ResourceGraphBuilder.AddExecutableApplication(...)`
  builder for code-first executable definition authoring with command
  configuration and volume mount attributes.

## Switch-over status

The graph runtime now supports serialized lifecycle operations, observed exits,
opt-in bounded crash recovery, metrics and host shutdown cleanup. It is suitable
for trusted foreground workloads within its documented execution-host constraints.
Detached lifetime, durable host recovery, log read/stream integration and strict
process containment remain gaps. See the [executable runtime contract](../../docs/resources/executable-applications.md).

## Local volume attachments

Opt into `AddLocalProcessVolumeAttachments()` on the execution host. Executable
resources can mount writable local filesystem volumes at relative paths under
an explicitly configured absolute working directory. Existing targets are never
replaced, and cleanup retains backing data. Read-only mounts are refused because
filesystem links cannot enforce them. See the [storage runtime contract](../../docs/resources/storage-and-volumes.md#local-process-attachments)
for host permissions, lifecycle ownership, platform requirements and production
limitations.
