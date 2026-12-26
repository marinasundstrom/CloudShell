#!/usr/bin/env bash
# Disposable SQL Server Developer fixture, reachable only on a random loopback port.
set -euo pipefail
cd "$(dirname "$0")/../.."
dotnet build CloudShell.Host --no-restore -m:4
host="$PWD/CloudShell.Host/bin/Debug/net11.0/CloudShell.Host.dll"
work=$(mktemp -d)
name=cs-lifecycle-$(openssl rand -hex 6)
cleanup() {
  docker rm -f "$name" >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT
password="Aa1!$(openssl rand -hex 24)"
MSSQL_SA_PASSWORD="$password" docker run -d --name "$name" --platform linux/amd64 \
  -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_SA_PASSWORD -p 127.0.0.1::1433 \
  mcr.microsoft.com/mssql/server:2022-latest >/dev/null
sql() {
  SQLCMDPASSWORD="$password" docker exec -i -e SQLCMDPASSWORD "$name" \
    /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -l 3 "$@"
}
for attempt in {1..60}; do
  if sql -Q 'SELECT 1' </dev/null >/dev/null 2>&1; then break; fi
  sleep 2
done
sql -Q 'CREATE DATABASE Lifecycle'
sql -d Lifecycle <eng/sql/lifecycle.sql
client="Aa1!$(openssl rand -hex 24)"
sql -d Lifecycle <<SQL
CREATE LOGIN fixture WITH PASSWORD = '$client';
CREATE USER fixture FOR LOGIN fixture;
GRANT SELECT, INSERT, UPDATE ON dbo.CloudShellLifecycleAssignments TO fixture;
GRANT SELECT, INSERT, UPDATE ON dbo.CloudShellPreparationAttempts TO fixture;
SQL
port=$(docker port "$name" 1433/tcp | cut -d: -f2)
export CloudShell__Lifecycle__Coordination__Provider=SqlServer
export CloudShell__Lifecycle__Coordination__ConnectionString="Server=127.0.0.1,$port;Database=Lifecycle;User ID=fixture;Password=$client;TrustServerCertificate=True;Connect Timeout=5"
unset client
cd "$work"
cat > create <<'EOF'
#!/bin/sh
set -eu
test -z "${CloudShell__Lifecycle__Coordination__ConnectionString-}"
test -n "$CLOUDSHELL_ATTEMPT_ID"
tenant=$CLOUDSHELL_TENANT_ID
env=${CLOUDSHELL_ENVIRONMENT_ID-}
echo "$CLOUDSHELL_EVENT $tenant $env $CLOUDSHELL_EVENT_ID" >> events
case "$CLOUDSHELL_EVENT" in
  TenantCreated)
    sleep 1
    touch "$tenant.ready" ;;
  EnvironmentCreated)
    test -f "$tenant.ready"
    mkdir "$tenant.active"
    trap 'rmdir "$tenant.active"' EXIT
    sleep 1
    if test "$env" = retry && ! test -f retry.ready; then exit 1; fi
    if test "$env" = disconnect; then
      touch disconnect.running
      while ! test -f disconnect.release; do sleep 0.1; done
    fi ;;
  *) exit 1 ;;
esac
EOF
chmod 700 create
export CloudShell__Lifecycle__TenantCreatedScript="$PWD/create"
export CloudShell__Lifecycle__EnvironmentCreatedScript="$PWD/create"
register() {
  CloudShell__ResourceStorage__Root="$PWD/$1" \
  CloudShell__EnvironmentAccess__TenantId="$2" \
  CloudShell__EnvironmentAccess__EnvironmentId="$3" \
    dotnet "$host" --create-environment
}
register first alpha test & a=$!
register second alpha TEST & b=$!
register third alpha prod & c=$!
register fourth beta test & d=$!
wait "$a"
wait "$b"
wait "$c"
wait "$d"
test "$(wc -l <events)" -eq 5
test "$(grep -c '^TenantCreated alpha ' events)" -eq 1
test "$(grep -ic '^EnvironmentCreated alpha test ' events)" -eq 1
grep -q '^EnvironmentCreated alpha prod ' events
grep -q '^EnvironmentCreated beta test ' events
if register first alpha retry; then exit 1; fi
touch retry.ready
register second alpha retry
register third alpha retry
test "$(wc -l <events)" -eq 7
test "$(grep '^EnvironmentCreated alpha retry ' events | sort -u | wc -l)" -eq 1
test "$(find . -name assignments.db | wc -l)" -eq 0
sql -d Lifecycle -Q "IF (SELECT COUNT(*) FROM dbo.CloudShellLifecycleAssignments WHERE CompletedUtc IS NOT NULL) <> 6 THROW 51000, 'Missing completion', 1;"
echo "Verified concurrent hosts, per-tenant ordering and cross-host retry"

# Disconnect only the fixture login in this disposable database while its handler is running.
register first alpha disconnect & interrupted=$!
for attempt in {1..100}; do
  if test -f disconnect.running; then break; fi
  sleep 0.2
done
test -f disconnect.running
sql -d Lifecycle <<'SQL'
DECLARE @session int = (SELECT session_id FROM sys.dm_exec_sessions
    WHERE login_name = 'fixture' AND database_id = DB_ID());
IF @session IS NULL THROW 51000, 'Missing fixture session', 1;
DECLARE @disconnect nvarchar(32) = CONCAT('KILL ', @session);
EXEC (@disconnect);
SQL
touch disconnect.release
if wait "$interrupted"; then exit 1; fi
register second alpha disconnect
register third alpha disconnect
test "$(grep -c '^EnvironmentCreated alpha disconnect ' events)" -eq 2
test "$(grep '^EnvironmentCreated alpha disconnect ' events | sort -u | wc -l)" -eq 1
sql -d Lifecycle -Q "IF (SELECT COUNT(*) FROM dbo.CloudShellLifecycleAssignments WHERE CompletedUtc IS NOT NULL) <> 7 THROW 51000, 'Missing completion', 1;"
sql -d Lifecycle <<'SQL'
IF (SELECT COUNT(*) FROM dbo.CloudShellPreparationAttempts) <> 9 THROW 51000, 'Missing attempts', 1;
IF (SELECT COUNT(*) FROM dbo.CloudShellPreparationAttempts WHERE Outcome = 'Succeeded') <> 7 THROW 51000, 'Missing success', 1;
IF (SELECT COUNT(*) FROM dbo.CloudShellPreparationAttempts WHERE Outcome = 'NonZeroExit' AND ExitCode = 1) <> 1 THROW 51000, 'Missing failure', 1;
IF (SELECT COUNT(*) FROM dbo.CloudShellPreparationAttempts WHERE FinishedUtc IS NULL AND Outcome IS NULL) <> 1 THROW 51000, 'Missing interruption', 1;
SQL
echo "Verified session loss and recovery"

# A host lacking a previously configured handler must not silently skip it.
if (unset CloudShell__Lifecycle__TenantCreatedScript; register first alpha prod); then exit 1; fi
docker rm -f "$name" >/dev/null
if register fourth gamma offline; then exit 1; fi
test "$(wc -l <events)" -eq 9
test "$(find . -name assignments.db | wc -l)" -eq 0
echo "Verified inconsistent settings and offline coordinator fail closed"
