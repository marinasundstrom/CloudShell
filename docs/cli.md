# CloudShell CLI

Use [blob commands](resources/blob-storage.md#cli) for object data.
They authenticate directly to the storage service with a separate token.

The CloudShell CLI is the command-line entry point for local-development and
automation workflows. Its command shape should be closer to Azure CLI than to a
single-purpose app launcher: command groups manage CloudShell surfaces and
operate the Control Plane through the same API used by remote clients.

The first supported responsibilities are:

- start, stop, and inspect a local Control Plane instance
- open an already-hosted CloudShell UI on a best-effort basis
- list resources, inspect resource details, and execute resource actions
  through the Control Plane API
- apply ResourceTemplate YAML documents through the Control Plane API, with
  JSON available as the alternative format
- configure local hosts-file name mappings for development names
- use identity when calling the Control Plane API

The CLI does not become a second Control Plane. It launches a distribution or
discovers an existing endpoint, then uses the Control Plane API for resource
operations.

Architecturally, the CLI consumes a resource template, launches or locates a
compatible Control Plane distribution, waits for its endpoint, and applies the
template through the Web API. After discovery it needs only the endpoint and
credentials. When it launches an application-scoped instance, it additionally
retains the process or service handle needed to own that instance's lifetime.

The same API operations apply to resident instances supervised by a future
CloudShell daemon and to externally hosted instances. The current commands
documented below do not yet constitute that target daemon architecture:
recorded PID/state-file management is an implementation precursor. See
[Control Plane execution model](future/control-plane-execution-model.md).

Use `-h` or `--help` after any command to display CLI usage without executing
it. For example, `cloudshell run --help` shows usage without launching a host.

## Interactive sign-in

Use a trusted installation with [CLI device authorization](authentication-and-authorization.md#cli-device-authorization)
enabled. Sign in once, then use resource commands against the active context.

```bash
cloudshell login https://team.example.org
cloudshell whoami
cloudshell environment list
cloudshell resource list
cloudshell logout
```

The CLI opens a browser and prints the verification URL and a short code.
If you're using a remote terminal, add `--no-browser` and open the URL on
another device. Enter only the code displayed in your own terminal. Check
the site and account before approving. The CLI waits for approval and
verifies the selected destination. A single accessible environment is
selected automatically. Otherwise choose an ID or pass `--environment test`.

The first command creates and activates the `default` context. Use a
different name for another installation or account.

```bash
cloudshell login https://team.example.org --context work --environment test
cloudshell whoami --context work
cloudshell login --context work
cloudshell logout --context work
```

- `whoami` verifies the active or named context with its destination. It
  shows the account name when supplied, actor fingerprint, installation,
  tenant and environment. It also works for profile-backed contexts.
- `login` without a URL renews the active login. Renew after expiry. Only
  the access token and expiry are stored. No refresh token is retained.
  Changing the account requires signing out first or choosing another name.
- Interactive contexts always use their own OS credential. Ambient tokens
  and active profiles cannot replace it. Explicit URL overrides and local
  processes do not inherit that credential.
- The CLI uses macOS Keychain, Linux Secret Service (libsecret and an
  unlocked default collection) or a Windows user-protected DPAPI file.
  A missing or locked store can prevent sign-in. There is no plaintext
  fallback. The context file holds a random login reference. Do not copy
  or delete it to manage credentials.
- `logout` works offline. It deletes the local credential and its context.
  It leaves browser sessions, copies of issued tokens and other contexts
  intact. Use the provider's controls for remote session revocation.
  `context clear` deactivates the current context without deleting it.

## Installation contexts

Start with a trusted [installation URL](connections.md) and a credential
for that installation. Use an existing [credential profile](sdk-clients.md)
or set `CLOUDSHELL_CONTROL_PLANE_TOKEN` through your secret manager.
For browser sign-in, use [interactive login](#interactive-sign-in).

```bash
cloudshell environment list https://team.example.org --profile developer
cloudshell context add team https://team.example.org --environment test --profile developer
cloudshell context show
cloudshell resource list
cloudshell template apply orders.yaml --mode update-existing
```

`context add` verifies and activates a new name. The environment ID is
required even when only one destination is available. Use a separate name
for each selection you want to keep. To change the environment saved under
the active name, list verified destinations and select an ID exactly as shown.

```bash
cloudshell environment list
cloudshell environment use staging
cloudshell context list
cloudshell context use team
cloudshell context clear
cloudshell context remove team
```

- `context list` shows local records offline. An asterisk marks the active
  selection. `context show` verifies it live and prints the actor fingerprint.
  `context use` rechecks a saved name before activating it. A failed
  selection leaves the prior context unchanged. To change accounts, add
  another name. `clear` deactivates the selection. `remove` deletes a profile-backed name.
  Use `logout` for interactive logins.
- `resource`, `template apply` and `lifecycle` use the active context and
  display the target. Each command rechecks the installation, principal,
  tenant and destination. An unavailable context fails the command.
  `--control-plane` explicitly targets a URL. An explicit `--state-dir`
  or `template apply --start` bypasses context selection for local use.
  With no active context, daemon discovery is unchanged.
- `run`, local daemon management, `ui open`, host mappings and Blob Storage
  data commands keep their own targets and lifetimes.
- The CLI stores names, installation URLs, verified identity metadata and
  optional profile names in `~/.cloudshell/contexts.json`. Use an absolute
  `CLOUDSHELL_CONFIG_DIR` to isolate configurations, including CI jobs.
  Protect this directory. The CLI writes neither credentials nor discovered
  destination URLs to the context file. Use only trusted installations.
- Explicit bearer tokens and `CLOUDSHELL_CONTROL_PLANE_TOKEN` take precedence
  over profile credentials. Unset the variable before using a different
  installation's profile. `--profile` or `CLOUDSHELL_PROFILE` at creation
  pins a profile name. Otherwise the CLI reads the active credential profile.

## YAML App Host MVP

The first supported installed local-development path is:

```bash
dotnet tool install --global CloudShell.Cli --version 0.1.0-preview.6

cd path/to/application
cloudshell run
```

`cloudshell run` discovers `cloudshell.yaml` in the current directory. It
starts the default `CloudShell.LocalDevelopmentHost` bundled in the same tool
package, waits for readiness, obtains the installed Resource model schema,
deserializes and applies the YAML template, and prints the CloudShell URL. The
host inherits the terminal output streams and remains owned by the CLI process
until Ctrl+C. This command does not create, reuse, or attach to a daemon.

Pass one explicit template path when the file has another name or location:

```bash
cloudshell run ./development/resources.yaml
```

The template directory is the host working/content root. Relative resource
paths therefore resolve from the YAML project directory. The bundled host's
published `wwwroot` remains its explicit web root so UI static assets are
served independently of the project directory. Host-owned data
defaults to `.cloudshell` beside the template, and an adjacent
`appsettings.json` is delegated to the development host when present. Use
`--data-dir`, `--host-settings`, or `--url` to override those defaults. Use
`--host-project` only when the project needs a custom host composition.
When no host settings file exists, the loopback-only default run disables
authentication for the zero-configuration MVP. Projects that enable
authentication do so explicitly through adjacent host settings.

The `CloudShell.Cli` tool and bundled development host share one NuGet package
version. The package excludes host runtime data and generated credentials.
The bundled host selects container-backed Configuration Store, Secrets Vault,
and Device Registry services, so an installed tool does not depend on the
CloudShell service source projects. The corresponding images must be available
to the configured container host. Source builds of
`CloudShell.LocalDevelopmentHost` retain process-backed defaults. See
[Built-in service runtime](built-in-service-runtime.md).
See `samples/YamlAppHost` for a YAML file backed by a runnable ASP.NET Core
project.

## Local Control Plane

Start a local Control Plane instance:

```bash
dotnet run --project CloudShell.Cli -- control-plane start
```

Use an explicit host project or URL when the defaults do not fit:

```bash
dotnet run --project CloudShell.Cli -- control-plane start \
  --host-project CloudShell.LocalDevelopmentHost/CloudShell.LocalDevelopmentHost.csproj \
  --url http://127.0.0.1:5200
```

The CLI records daemon state in `.cloudshell/control-plane.json` by default.
That state contains the process id, Control Plane URL, host project path, and
start time. It can also record the selected data directory when `--data-dir`
is supplied. It must not contain credentials or secret values.

Use `--data-dir` when a launcher or sample should keep CloudShell databases
and local host data next to the launcher project instead of under the host
profile project:

```bash
dotnet run --project CloudShell.Cli -- control-plane start \
  --host-project CloudShell.LocalDevelopmentHost/CloudShell.LocalDevelopmentHost.csproj \
  --state-dir samples/CSharpAppHost/.cloudshell \
  --data-dir samples/CSharpAppHost/.cloudshell
```

Inspect or stop the recorded process:

```bash
dotnet run --project CloudShell.Cli -- control-plane status
dotnet run --project CloudShell.Cli -- control-plane stop
```

## CloudShell UI

Open CloudShell UI in the default browser:

```bash
dotnet run --project CloudShell.Cli -- ui open
```

`ui open` is best effort. If `--url` is omitted, the CLI opens the recorded
local Control Plane URL, which works when the distribution also serves the UI.
Use an explicit URL when the UI is hosted elsewhere:

```bash
dotnet run --project CloudShell.Cli -- ui open --url http://127.0.0.1:5096
```

## Lifecycle events

Use the active Control Plane profile or `CLOUDSHELL_CONTROL_PLANE_TOKEN`
with an admitted Control Plane administrator account. Use HTTPS for a
remote destination. For a local [recovery host](resource-storage.md#recovery-host)
list events, correct the provisioning problem, then retry a single ID.

```sh
cloudshell lifecycle list --control-plane http://127.0.0.1:5097
cloudshell lifecycle list --history --control-plane http://127.0.0.1:5097
cloudshell lifecycle retry <event-id> --control-plane http://127.0.0.1:5097
```

The list shows the latest attempt for each creation event and startup phase.
Use `--history` for the latest 50 attempts in each group, newest first,
including earlier failures after a successful retry. Match the attempt ID
to the provisioner logs. Retry takes the event ID, never the attempt ID.
For manual retries, compare **Initiator fingerprint** across attempts and
match **Access audit event** to the destination's private audit record.
`Initiator not recorded` indicates a retry without attribution.
See [preparation diagnostics](resource-storage.md#preparation-history).

Replace `<event-id>` with the GUID shown as incomplete and retryable.
Both commands use the [active context](#installation-contexts) by default
and accept `--state-dir` to explicitly discover a local daemon. Retry exits nonzero for stale events, lost access or
unconfirmed delivery. Refresh the list before another attempt. The CLI
never submits executable paths or script arguments.

## Resource Operations

List resources from the recorded local Control Plane:

```bash
dotnet run --project CloudShell.Cli -- resource list
```

List resources from a specific Control Plane:

```bash
dotnet run --project CloudShell.Cli -- resource list \
  --control-plane https://control-plane.example.com
```

Filter by type, class, or registration state:

```bash
dotnet run --project CloudShell.Cli -- resource list \
  --type application.container-app \
  --class Service \
  --registered true
```

Show a single resource before executing operations on it:

```bash
dotnet run --project CloudShell.Cli -- resource show application:api
```

The detail view includes resource identity, type, lifecycle state, endpoint
contracts, resolved endpoint addresses, dependencies, actions, attributes, and
capabilities. Use the action IDs from this output with
`resource action execute`.

Execute a resource action through the Control Plane API:

```bash
dotnet run --project CloudShell.Cli -- resource action execute application:api start
```

Action execution supports dependency and dependent-resource switches that map
to the Control Plane resource-action contract:

```bash
dotnet run --project CloudShell.Cli -- resource action execute application:api start \
  --start-dependencies

dotnet run --project CloudShell.Cli -- resource action execute application:api stop \
  --ignore-dependent-warning
```

## Apply Resource Templates

Preview against the selected destination using the same mode as apply.
The JSON result contains safe change summaries, diagnostics and a review
token. Invalid plans exit nonzero. For example, with jq installed:

```bash
cloudshell template preview orders.yaml --mode update-existing > plan.json &&
  token=$(jq -er .reviewToken plan.json) &&
  cloudshell template apply orders.yaml --mode update-existing --review-token "$token"
```

See [deployment preview](resource-templates.md#deployment-preview) for review limits.

Apply a ResourceTemplate document to the recorded local Control Plane:

```bash
dotnet run --project CloudShell.Cli -- template apply ./cloudshell.template.yaml
```

Apply to a specific remote or split Control Plane:

```bash
dotnet run --project CloudShell.Cli -- template apply ./cloudshell.template.yaml \
  --control-plane https://control-plane.example.com
```

For a [scoped deployment](resource-templates.md#scoped-template-deployment),
choose an existing group and use a credential for the intended destination.
The CLI reads `CLOUDSHELL_CONTROL_PLANE_TOKEN` or the active profile and
loads the schema from the selected Control Plane. For example, save this
as `orders.yaml` and replace the image with a published digest.

```yaml
name: Orders
environmentId: test
metadata:
  resourceGroup.id: orders
resources:
  - type: application.container-app
    name: orders
    image: registry.example.test/orders@sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
```

```bash
cloudshell template apply orders.yaml --control-plane https://test.example.org --mode create-only
cloudshell template apply orders.yaml --control-plane https://test.example.org --mode create-or-update
```

Keep the resource ID stable when changing the image digest. Use
`--mode update-existing` to prevent accidental creation. Exit status 0
means the template committed without error diagnostics. A denied or
uncommitted apply or a committed result with errors exits 1. Compare
[desired and serving revisions](resource-templates.md#deployment-revisions)
and check readiness after commit. Use `cloudshell resource show application.container-app:orders`
to refresh the observation. Invalid command usage exits 2.

YAML is the preferred authoring format. Use `.json` when a workflow needs the
JSON `ResourceTemplate` projection used by the Control Plane API.

For this MVP, prefer `cloudshell run` with a project-local YAML file. A future
launcher app can declare the same distributed application in code while
retaining the same foreground host and ResourceTemplate boundary. `template
apply` remains the lower-level operation for scripts, SDKs, automation, and
already-running Control Planes.
Launcher apps should target `CloudShell.LocalDevelopmentHost` by default. Use a
custom host project only when the Control Plane/UI process needs additional
host-specific extensions or services.

Use `--start` when the CLI should launch the local Control Plane distribution
before applying the template. The same daemon options used by `control-plane
start` can be supplied when the default host project, URL, state directory, or
build behavior does not fit:

```bash
dotnet run --project CloudShell.Cli -- template apply ./cloudshell.template.yaml \
  --start \
  --host-project CloudShell.LocalDevelopmentHost/CloudShell.LocalDevelopmentHost.csproj \
  --url http://127.0.0.1:5097 \
  --state-dir samples/TypeScriptAppHost/.cloudshell \
  --data-dir samples/TypeScriptAppHost/.cloudshell \
  --no-build
```

If the selected state directory already records a running Control Plane
process, `--start` reuses that process. Host process environment variables and
authentication settings are only applied when the CLI starts a new process; use
`control-plane stop --state-dir <dir>` before relaunching with different host
configuration, or pass credentials that match the running host.

`--data-dir` is forwarded to the host as `CloudShell:DataDirectory`. Relative
CloudShell-owned persistence paths, local user settings, orchestration
settings, platform resource files, and built-in service definition files use
that directory as their base when the host supports the setting.

The `--start` path uses the CLI's recorded local process state and remains
separate from the foreground `cloudshell run` lifecycle.

Use a verified [installation context](#installation-contexts) to avoid
repeating the URL. Use `--control-plane` to override it for one command.

The apply mode defaults to `create-or-update`. Supported modes are:

- `create-or-update`
- `create-only`
- `update-existing`

For example:

```bash
dotnet run --project CloudShell.Cli -- template apply ./cloudshell.template.yaml \
  --mode update-existing
```

## Identity

CLI commands that call the Control Plane API can pass a bearer token:

```bash
dotnet run --project CloudShell.Cli -- template apply ./cloudshell.template.yaml \
  --bearer-token "$TOKEN"
```

The same token can be supplied through `CLOUDSHELL_CONTROL_PLANE_TOKEN`. If no
bearer token is supplied, commands read the active CloudShell profile from
`~/.cloudshell/config.json` or `CLOUDSHELL_CONFIG_DIR`, with
`CLOUDSHELL_PROFILE` selecting a profile. The first supported profile
credential kind is `staticBearer`, matching the SDK client profile contract.

[Interactive sign-in](#interactive-sign-in) uses a separate OS credential
per login. Existing profile credentials remain available for automation.

## Local Host Name Mappings

The CLI can add or remove local hosts-file mappings for development names:

```bash
dotnet run --project CloudShell.Cli -- host names add api.local.test 127.0.0.1
dotnet run --project CloudShell.Cli -- host names remove api.local.test
```

On macOS and Linux the default target is `/etc/hosts`. On Windows the default
target is the system hosts file under `drivers/etc/hosts`. Those files usually
require elevated privileges. The CLI does not silently run `sudo`; if the
write is denied, rerun the command elevated or use a custom file:

```bash
sudo dotnet run --project CloudShell.Cli -- host names add api.local.test 127.0.0.1

dotnet run --project CloudShell.Cli -- host names add api.local.test 127.0.0.1 \
  --hosts-file ./hosts.dev
```

Use `--dry-run` to inspect the planned change without writing:

```bash
dotnet run --project CloudShell.Cli -- host names add api.local.test 127.0.0.1 \
  --dry-run
```

CLI-managed names use the same CloudShell marker block as the local hostname
provider:

```text
# BEGIN CloudShell local hostnames
127.0.0.1 api.local.test
# END CloudShell local hostnames
```
