# Installing a CloudShell server

## Self-service tenant signup

Signup is **off by default**. Use it on a fresh combined host dedicated
to one new tenant. Anyone who can reach the signup page and verify an email
address can claim this slot. Limit network access accordingly. For a server
that needs an initial platform administrator, use [guided setup](#guided-setup).

Configure the normal HTTPS listener and certificate, then add this section
to the host configuration before starting CloudShell without `--setup`.

```json
{
  "CloudShell": {
    "TenantSignup": {
      "Enabled": true,
      "InstallationId": "engineering",
      "EnvironmentId": "development",
      "PublicOrigin": "https://team.example.org",
      "Smtp": {
        "Host": "smtp.example.org",
        "Port": 587,
        "From": "signup@example.org"
      }
    }
  }
}
```

The public origin must match the request scheme, host and port seen by
the server. The SMTP relay must support STARTTLS. For authenticated delivery
provide both `CloudShell__TenantSignup__Smtp__Username` and
`CloudShell__TenantSignup__Smtp__Password` through private host configuration.
For local testing only, a loopback origin can use HTTP from a loopback
client and an unauthenticated loopback IP relay can use plaintext SMTP.
Set `EnableCliLogin` inside `TenantSignup` to true to allow browser-approved
CLI login. It defaults to false. The environment defaults to `development`.

1. Open the host root or `/account/signup`. Enter your email address and
   select **Send verification code**.
2. Enter the code in the original tab within ten minutes. Choose and confirm
   a strong password. Select **Create tenant**. A failed verification consumes
   the code. Wait one minute between requests for the same address.
3. When the normal portal starts, sign in with that address and password.
   Open **Tenant console** to [invite users and manage roles](administration.md#tenant-ownership).

The signup server only serves onboarding. It limits form submissions to 30
per minute across the host. A restart invalidates outstanding codes. Only
one tenant can be created on this Control Plane, even if the setting remains
enabled. Disable it after provisioning and remove delivery credentials.
An interrupted signup requires the same email, password and setup directory
with signup enabled. Restart the host and request a fresh code. Existing
assignments and guided setup cannot be claimed through this page.

## Guided setup

Publish the combined host to a new directory. From a source checkout, run

```sh
dotnet publish CloudShell.Host -c Release -o ./server
cd server
dotnet CloudShell.Host.dll --setup
```

Run setup as the account that will operate the server. Use a private working
directory and private temporary directory. Configure storage, preparation
scripts and the normal server addresses before setup. For a service deployment,
set `CloudShell__SetupDirectory` to a persistent private location outside the
publish directory so replacing binaries keeps the installation intact.

1. Open the temporary `http://127.0.0.1` address printed in the terminal.
   Read the one-time code from the indicated file and enter it in the browser.
   For a remote server, use an SSH local port forward to its loopback address
   with the same port at both ends. Keep the setup port private.
2. Name the installation and first environment. Leave the tenant blank for
   standalone use or supply the tenant ID for membership checks. Choose whether
   developers can approve CLI sign-in in their browser.
3. Review the assignment and create the first full administrator. Enter an
   email and confirm a password of 12–256 characters with uppercase and
   lowercase letters, a digit and a symbol. Use **Edit environment** to
   correct IDs before selecting **Install CloudShell**.
4. Choose **Start CloudShell**. Open the normal server address from the
   terminal and sign in with the new account. Configure HTTPS before making
   the server available to the team. If CLI login is enabled, verify
   [sign-in](cli.md#interactive-sign-in) from a workstation using your URL.

```sh
cloudshell login https://team.example.org
cloudshell whoami
```

The installer listens only on loopback for up to 30 minutes. Unlocking
deletes the code file. Continue in the same tab. If interrupted before
completion, stop the process and repeat `--setup` using the same settings.
Once provisioning begins the assignment is fixed. Resolve any storage or
preparation failures on the host and retry with the same account details.

After installation, run `dotnet CloudShell.Host.dll` from the same directory
on every start. This also works if you closed the wizard on the completion
screen. The host refuses another installation over the saved assignment.

## After sign-in

Open [Service administration or Tenant console](administration.md) in the
workspace. The first administrator can use both in a tenant installation.
Choose a narrower role for ongoing operations.

## Installation ownership

The combined host supports a new single-environment installation with
persistent built-in Identity and SQLite. A standalone environment has no
tenant. An environment assigned to a tenant requires explicit membership.
Existing installations, external sign-in, shared databases and additional
Control Planes continue to use [host configuration](hosting-model.md).
Local launchers and `cloudshell run` keep their own startup behavior.

`CloudShellInstallationSetup` is a host-only operation. No management API
accepts initial administrator credentials or storage paths. Host integrations
load the committed assignment before calling `AddCloudShellControlPlane`,
including for lifecycle commands. The administrator chooses installation,
tenant and environment IDs and whether to enable built-in CLI login.
Use stable ASCII identifiers up to 100 characters with letters, digits,
dots, underscores and hyphens.

## State and recovery

The host keeps installation metadata under `.cloudshell/installation`
relative to its content root. Set `CloudShell:SetupDirectory` on the host
to use a persistent private directory outside the web root. Keep the same
content root and settings for setup, normal startup and disaster recovery.
Restrict the directory and its parents to the service owner. Back up
the assignment with its databases and any configured external storage.

- Before preparation, setup records the immutable plan and a random
  administrator ID in `pending.json`. Credentials are never written to
  the plan. Normal startup refuses an unfinished plan.
- The [storage allocator](resource-storage.md) uses the configured state
  root or data directory, defaulting to `data` under the setup directory.
  Configure mounted files, mount checks and preparation handlers on the
  host before installing. Setup runs the existing lifecycle and startup
  handlers, checks file allocation and initializes both databases.
- The first administrator and role assignment share an Identity database
  transaction. On success the host renames the pending file to
  `installation.json`. Normal startup disables public account setup.
  If publication was interrupted after creation, supply the original
  administrator credentials on retry. External work cannot be rolled back.
- For a tenant, the host admits that user's Identity cookie and, if enabled,
  its built-in bearer identity. Host-created accounts need separate
  [environment membership](authentication-and-authorization.md#tenant-membership-and-environment-admission)
  and resource permissions. [Tenant invitations](administration.md#local-invitations)
  provision both on acceptance. Additional host-configured member entries can
  use numeric keys. The installer reserves `setup-cookie` and `setup-bearer`.
- Startup reloads the assignment for every run. Do not edit the assignment
  to rename an environment, switch tenants or move data. Setup provides
  no migration or reset operation. Keep configured provider settings
  consistent across restarts.
