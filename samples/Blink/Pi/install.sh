#!/usr/bin/env bash
set -euo pipefail
stage=$1
exec 9>.install.lock
flock 9
units="$HOME/.config/systemd/user"
mkdir -p "$units"
chmod 600 "$stage/device.env"
# Verify the Pi can authenticate to the CloudShell host without an interactive prompt.
ssh -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=10 blink-host true
previous=$(readlink current || true)
ln -s "$stage" "$stage.next"
mv -Tf "$stage.next" current
install -m 644 "$stage"/blink-{device,link}.service "$units/"
systemctl --user daemon-reload
systemctl --user enable --now blink-link.service
systemctl --user enable blink-device.service
systemctl --user restart blink-device.service
if [[ $previous == release.* && $previous != */* && $previous != "$stage" ]]; then rm -rf -- "$previous"; fi
