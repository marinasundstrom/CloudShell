#!/usr/bin/env bash
set -euo pipefail

if [[ $# != 3 || $1 == -* || -z $1 ]]; then
  echo "Usage: $0 user@pi.local device-name group" >&2
  exit 2
fi
pi=$1
export BLINK_NAME=$2 BLINK_GROUP=$3
for value in "$BLINK_NAME" "$BLINK_GROUP"; do
  [[ $value =~ ^[a-zA-Z0-9_-]{1,64}$ ]] || { echo "Use a name and group of 1–64 letters, digits, underscores or hyphens." >&2; exit 2; }
done
: "${BLINK_ENROLLMENT_TOKEN:?Set the device enrollment token}"
: "${BLINK_MQTT_PASSWORD:?Set the broker password}"
if [[ -n ${BLINK_GPIO:-} && ! $BLINK_GPIO =~ ^[0-9]+$ ]]; then
  echo "BLINK_GPIO must be a BCM pin number." >&2
  exit 2
fi

cd "$(dirname "$0")"
[[ $(ssh -o BatchMode=yes "$pi" uname -m) == aarch64 ]] || { echo "A 64-bit Raspberry Pi OS installation is required." >&2; exit 1; }
umask 077
bundle=$(mktemp -d)
trap 'rm -rf "$bundle"' EXIT
dotnet publish Device -c Release -r linux-arm64 --self-contained -o "$bundle/app"
cp Pi/* "$bundle/"
for name in BLINK_NAME BLINK_GROUP BLINK_ENROLLMENT_TOKEN BLINK_MQTT_PASSWORD; do
  printf 'export %s=%q\n' "$name" "${!name}"
done > "$bundle/device.env"
if [[ -n ${BLINK_GPIO:-} ]]; then printf 'export BLINK_GPIO=%q\n' "$BLINK_GPIO" >> "$bundle/device.env"; fi
# Use a private staging directory on the Pi. Keep credentials off the SSH command line.
COPYFILE_DISABLE=1 tar -C "$bundle" -czf - . | ssh -o BatchMode=yes "$pi" '
  set -eu
  umask 077
  mkdir -p "$HOME/.local/share/cloudshell-blink"
  cd "$HOME/.local/share/cloudshell-blink"
  stage=$(mktemp -d release.XXXXXXXX)
  trap '\''if [ -d "$stage" ] && [ "$(readlink current || true)" != "$stage" ]; then rm -rf "$stage"; fi'\'' EXIT
  tar -xzf - -C "$stage"
  bash "$stage/install.sh" "$stage"
'
