#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")"
sample_dir="$PWD"
control_plane=http://127.0.0.1:7285
state_dir="${CLOUDSHELL_STATE_DIR:-$sample_dir/.cloudshell}"
cli() { dotnet run --no-build --project ../../CloudShell.Cli -- "$@"; }

case "${1:-run}" in
  run|start)
    : "${BLINK_REGISTRY_SECRET:?Set the registry management secret}"
    : "${BLINK_ENROLLMENT_TOKEN:?Set the device enrollment token}"
    : "${BLINK_OPERATOR_KEY:?Set the operator key}"
    : "${BLINK_MQTT_PASSWORD:?Set the broker password}"
    export CloudShell__DeviceRegistryService__EnrollmentToken="$BLINK_ENROLLMENT_TOKEN"
    export CloudShell__DeviceRegistryService__ManagementClientSecret="$BLINK_REGISTRY_SECRET"
    mode="${1:-run}"
    if [[ $# -gt 0 ]]; then shift; fi
    if [[ "$mode" == start ]]; then
      template_dir="$(mktemp -d)"
      template="$template_dir/blink.yaml"
      trap 'rm -f "$template"; rmdir "$template_dir"' EXIT
      dotnet run --no-build --project AppHost > "$template"
      dotnet run --project ../../CloudShell.Cli -- template apply "$template" --start \
        --state-dir "$state_dir" --host-settings "$sample_dir/AppHost/appsettings.json" \
        --host-project "$sample_dir/../../CloudShell.LocalDevelopmentHost/CloudShell.LocalDevelopmentHost.csproj" \
        --control-plane "$control_plane" --url "$control_plane" --timeout-seconds 300 "$@"
      exit
    fi
    exec dotnet run --no-build --project AppHost -- "--$mode" --state-dir "$state_dir" \
      --host-project "$sample_dir/../../CloudShell.LocalDevelopmentHost/CloudShell.LocalDevelopmentHost.csproj" \
      --control-plane "$control_plane" --url "$control_plane" "$@"
    ;;
  services)
    for resource in iot.device-registry:blink-devices application.dotnet-app:blink-broker application.dotnet-app:blink-service; do
      cli resource action execute "$resource" start --control-plane "$control_plane"
    done
    ;;
  scale-out) cli resource action execute application.dotnet-app:blink-service-two start --control-plane "$control_plane" ;;
  stop) cli control-plane stop --state-dir "$state_dir" ;;
  *) echo "Usage: $0 [run|start|services|scale-out|stop]" >&2; exit 2 ;;
esac
