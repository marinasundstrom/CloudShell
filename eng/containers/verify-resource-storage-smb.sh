#!/usr/bin/env bash
# Disposable SMB3 server and Linux client. No host paths or published ports.
set -euo pipefail
cd "$(dirname "$0")/../.."
dotnet build CloudShell.BlobStorageService.Tests --no-restore -m:4
id=cs-share-$(openssl rand -hex 6)
server=$id-server
client=$id-client
cleanup() {
  docker rm -f "$client" "$server" >/dev/null 2>&1 || true
  docker network rm "$id" >/dev/null 2>&1 || true
  docker image rm "$client" "$server" >/dev/null 2>&1 || true
}
trap cleanup EXIT
docker build -q -t "$server" - <<'EOF'
FROM alpine:3.24
RUN apk add --no-cache samba-server samba-common-tools cifs-utils
EOF
docker build -q -t "$client" - <<'EOF'
FROM mcr.microsoft.com/dotnet/sdk:11.0
RUN apt-get update && apt-get install -y --no-install-recommends cifs-utils
EOF
docker network create --internal "$id" >/dev/null
docker run -d --name "$server" --network "$id" "$server" sleep 900 >/dev/null
docker run -d --name "$client" --network "$id" --cap-add SYS_ADMIN --cap-add DAC_READ_SEARCH "$client" sleep 900 >/dev/null
docker exec -i "$server" sh -eu <<'EOF'
cat >/etc/samba/smb.conf <<'CONF'
[global]
server role = standalone server
security = user
server min protocol = SMB3
server signing = mandatory
smb ports = 445
load printers = no
disable spoolss = yes
[storage]
path = /srv/storage
read only = no
valid users = one two three
force directory mode = 0700
directory mask = 0700
create mask = 0600
force create mode = 0600
follow symlinks = no
CONF
mkdir -p /srv/storage
echo fixture > /srv/storage/.cloudshell-root-id
digest() { printf '%s' "$1" | sha256sum | cut -d' ' -f1; }
assign() {
  adduser -D -H "$1"
  dir=/srv/storage/tenant-$(digest "$2")/env-$(digest "$3")
  mkdir -p "$dir"
  chmod 700 "$dir"
  chown "$1" "$dir"
}
assign one alpha TEST
assign two alpha PROD
assign three beta TEST
EOF
ip=$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$server")
for user in one two three; do
  password=$(openssl rand -hex 24)
  printf '%s\n%s\n' "$password" "$password" | docker exec -i "$server" smbpasswd -s -a "$user"
  printf 'username=%s\npassword=%s\n' "$user" "$password" |
    docker exec -i "$client" sh -c 'umask 077; cat >"/tmp/$1.cred"' sh "$user"
  unset password
done
docker exec -d "$server" smbd -F --no-process-group
docker exec -i "$client" bash -seu -- "$ip" <<'EOF'
cat >/usr/local/bin/create-assignment <<'SCRIPT'
#!/bin/sh
# Exclusive writes make duplicate delivery fail the test.
set -euC
umask 077
test -n "$CLOUDSHELL_EVENT_ID"
if test "$CLOUDSHELL_EVENT" = TenantCreated; then
  printf '%s' "$CLOUDSHELL_TENANT_ID" > "$CLOUDSHELL_STATE_ROOT/$CLOUDSHELL_PARTITION/tenant.created"
else
  test "$CLOUDSHELL_EVENT" = EnvironmentCreated
  test "$(cat "$CLOUDSHELL_STATE_ROOT/$(dirname "$CLOUDSHELL_PARTITION")/tenant.created")" = "$CLOUDSHELL_TENANT_ID"
  test "$(cat "$CLOUDSHELL_FILES_ROOT/.cloudshell-root-id")" = fixture
  mkdir "$CLOUDSHELL_FILES_ROOT/$CLOUDSHELL_PARTITION/files"
  printf '%s/%s' "$CLOUDSHELL_TENANT_ID" "$CLOUDSHELL_ENVIRONMENT_ID" > "$CLOUDSHELL_FILES_ROOT/$CLOUDSHELL_PARTITION/files/created"
fi
SCRIPT
chmod 755 /usr/local/bin/create-assignment
cat >/usr/local/bin/prepare-environment <<'SCRIPT'
#!/bin/sh
set -eu
umask 077
test "$(cat "$CLOUDSHELL_FILES_ROOT/.cloudshell-root-id")" = fixture
test -f "$CLOUDSHELL_FILES_ROOT/$CLOUDSHELL_PARTITION/files/created"
printf '%s/%s' "$CLOUDSHELL_TENANT_ID" "$CLOUDSHELL_ENVIRONMENT_ID" > "$CLOUDSHELL_FILES_ROOT/$CLOUDSHELL_PARTITION/files/prepared"
SCRIPT
chmod 755 /usr/local/bin/prepare-environment
for user in one two three; do
  mkdir "/mnt/$user"
  for attempt in {1..10}; do
    if mount.cifs "//$1/storage" "/mnt/$user" -o "credentials=/tmp/$user.cred,vers=3.1.1,uid=10001,gid=10001,nosharesock,dir_mode=0700,file_mode=0600,cache=none,actimeo=0"; then break; fi
    sleep 1
  done
  rm "/tmp/$user.cred"
  test "$(cat "/mnt/$user/.cloudshell-root-id")" = fixture
done
EOF
echo "Verified three authenticated mounts"
docker cp CloudShell.BlobStorageService.Tests/bin/Debug/net11.0/. "$client:/tests"
docker exec --user 10001:10001 -e HOME=/tmp -e CLOUDSHELL_SMB_FIXTURE=1 -w /tests "$client" \
  dotnet vstest CloudShell.BlobStorageService.Tests.dll --TestCaseFilter:FullyQualifiedName~ManagedBlobsRespectServerPermissionsAcrossLiveMounts \
  --Logger:"trx;LogFileName=share.trx" --ResultsDirectory:/tmp/results
docker exec "$client" grep -q 'total="1" executed="1" passed="1"' /tmp/results/share.trx
