# Installing a CloudShell server

## Self-service tenant signup

Signup is **off by default**. Use it on a fresh combined host dedicated
to one new tenant. Anyone who can reach the signup page and verify an email
address can claim this slot. Limit network access accordingly. For a server
that needs an initial platform administrator, use [guided setup](#guided-setup).

Choose [OpenID Connect](#signup-with-openid-connect) for a provider-managed
tenant or follow the email workflow below. Both require explicit enablement.

### Signup with email and password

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

### Signup with OpenID Connect

Register a client in the trusted provider, for example a Keycloak realm.
Use authorization code flow with PKCE and an exact redirect URI of
`https://team.example.org/signin-tenant`. Allow the `openid`, `profile`
and `email` scopes. Include `sub`, `email` and `email_verified` in the
signed ID token. Only use a provider that actually verifies email ownership.
Supply the client secret through private host configuration
(`Authentication__OpenIdConnect__ClientSecret` for a confidential client).

Configure the normal HTTPS listener and use this configuration on a fresh
combined host. No SMTP settings are required.

```json
{
  "CloudShell": {
    "TenantSignup": {
      "Enabled": true,
      "Provider": "OpenIdConnect",
      "InstallationId": "engineering",
      "EnvironmentId": "development",
      "PublicOrigin": "https://team.example.org"
    }
  },
  "Authentication": {
    "Mode": "Identity",
    "OpenIdConnect": {
      "Authority": "https://identity.example.org/realms/team",
      "ClientId": "cloudshell-portal"
    }
  }
}
```

Leave `Authentication:Mode` at `Identity` for CloudShell membership storage.
The separate `TenantSignup:Provider` selects who verifies identities.
Use the exact issuer as authority. Discovery and callback use HTTPS.
For tests only, loopback metadata can use HTTP with `RequireHttpsMetadata`
set to false.

1. Open `/account/signup`, continue to the provider, check the verified
   email shown on return and select **Create tenant**. An interrupted signup
   must resume with the same provider account and client.
2. Sign in through the provider. In **Tenant console**, invite a Reader or
   Contributor and deliver the one-time invitation code privately.
3. The recipient signs in with their invited account and enters the code
   on return. A verified email on its own grants no access. Subsequent
   sign-ins use the [external login link](administration.md#external-tenant-membership).

Turn off `TenantSignup:Enabled` after provisioning. Keep the public origin,
provider configuration and client credentials available for future sign-ins.
The saved assignment determines the sign-in provider. Existing installations
cannot change providers by enabling signup. Sign out of the identity provider
separately on shared devices.

For [ownership transfer](administration.md#ownership-changes) and
[external owner recovery](administration.md#recover-an-external-owner-account), configure
the provider to honor `prompt=login` and `max_age=0` and include `auth_time`
in the signed ID token. Keep clocks synchronized. CloudShell rejects a missing
authentication time or one earlier than the request. No extra
callback URL or provider management permissions are required.

Keep the active provider subject intact during recovery. In Keycloak,
support can issue a temporary password on the existing user and require a
password change at sign-in. The test fixture uses realm administration
credentials to simulate this support action. Keep those credentials out of
the CloudShell host.

The following test uses Docker and Playwright Chromium with two disposable
Keycloak realms. It exercises signup, invitations, suspension, transfer,
recovery, linking and migration. It then switches enrollment, retires the
original provider and removes the original test realm before restarting
CloudShell without the old client configuration.

```sh
dotnet test CloudShell.Sample.Tests -p:BrowserTests=true --filter FullyQualifiedName~TenantProviderBrowserTests
```

### Enable an additional sign-in provider

On a combined host already provisioned through local or OIDC tenant signup,
set `CloudShell:TenantSignup:PublicOrigin` to the portal's HTTPS origin.
Keep signup disabled. Register a separate authorization code client with
the exact redirect URI `https://team.example.org/signin-tenant-linked`
using your own portal origin. Choose a trusted issuer distinct from the
original provider. Require PKCE, `form_post`, fresh authentication with
`prompt=login` and `max_age=0`, and signed `sub`, `auth_time`, `email` and
`email_verified` claims. Add the following section under `Authentication`.

```json
{
  "LinkedOpenIdConnect": {
    "Enabled": true,
    "Authority": "https://identity.example.org/realms/alternate",
    "ClientId": "cloudshell-linked"
  }
}
```

Supply `Authentication__LinkedOpenIdConnect__ClientSecret` privately for a
confidential client. Restart the host. Users can now [link an account](administration.md#linked-sign-in-methods).
Initially the second provider can only sign in linked users. It can handle
enrollment after the switch and owner recovery for destination accounts.
Before any migration or enrollment switch, disabling the second provider
hides its controls and blocks new sign-ins through it. Existing links
persist. Keep the issuer and client stable. Changing either prevents the
old link from matching. Restore the original configuration before removing
links. Existing sessions follow normal CloudShell revocation rules.

### Enable provider migration

On an OIDC signup installation, configure the [additional provider](#enable-an-additional-sign-in-provider)
and verify it before allowing migration. Back up the Identity database
and installation together. Set `Authentication:LinkedOpenIdConnect:AllowMigration`
to `true` and restart. This is disabled by default. Users can now
[migrate their own accounts](administration.md#provider-migration).

Keep both clients configured during migration. The original issuer handles
enrollment until the [enrollment switch](#switch-enrollment-and-retire-the-original-provider).
The destination handles sign-in, ownership transfer verification and
owner recovery for migrated accounts.

Set `AllowMigration` to `false` and restart to close migration without
reversing completed changes. Once a user migrates, startup rejects a
disabled destination, a changed issuer or client ID, or an inconsistent
migration binding. Restore the matching configuration and login records
before restarting. Client secrets can still rotate.

### Switch enrollment and retire the original provider

These are two separate host administrator actions for an installed OIDC
tenant. Both are off by default. Back up the installation and Identity
database together. Stop the single combined host before changing settings.
Verify the destination with a migrated owner before retiring the original
provider. Leave self-service signup disabled.

1. With both clients configured, set
   `Authentication:LinkedOpenIdConnect:UseForEnrollment` to `true` and
   restart. Check the issuer on the sign-in page. Test a new invitation.
   Existing codes still require the verified invited email through the
   destination. The original provider can only sign in existing users.
2. Keep `AllowMigration` enabled until every account has migrated. Have
   the Tenant Owner check the remaining count under **Tenant console →
   Invitations**. A secondary link alone is insufficient. Suspended accounts count. Resolve
   them with their owners under your access policy before proceeding.
3. Set `Authentication:LinkedOpenIdConnect:RetireOriginal` to `true` and
   restart. The host checks the persisted enrollment assignment, destination
   login bindings and remaining accounts before recording retirement. If
   blocked, clear `RetireOriginal`, keep the original client configured and
   restart. Pending invitations with no active account do not block retirement.
4. Verify destination sign-in, invitations and owner recovery. Remove the
   original `Authentication:OpenIdConnect` settings and its client secret.
   You can clear the two action flags. Keep the destination configured under
   `Authentication:LinkedOpenIdConnect`, including `Enabled`, and keep
   the same `/signin-tenant-linked` redirect URI.

Each completed change persists in `installation.json`. Removing a flag
does not undo it. Retirement removes the original sign-in handler and
callback. The installation retains the original issuer and client ID as
historical metadata. CloudShell does not delete anything at the provider.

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
Existing installations, other external sign-in modes, shared databases and additional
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
  no data migration or reset operation. For identity provider changes,
  follow the [enrollment and retirement steps](#switch-enrollment-and-retire-the-original-provider).
