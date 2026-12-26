# Service and tenant administration

CloudShell separates support for the service from administration of a tenant.
Grant the smallest role needed. Permissions are additive. An account with
the wildcard administrator role retains every permission.

| Built-in role | Scope and permissions |
| --- | --- |
| `CloudShell.ServiceAdministrator` | Read the directory, inspect local accounts, see aggregate usage and manage enrollment with `service.directory.read`, `identity.users.inspect`, `administration.usage.read` and `service.tenants.manage`. |
| `CloudShell.HelpDesk` | [Look up one local account](authentication-and-authorization.md#help-desk-account-inspection) by email. No directory listing. |
| `CloudShell.TenantAdministrator` | Read members and usage, invite users and manage their access with `tenant.members.read`, `administration.usage.read`, `tenant.members.invite` and `tenant.members.manage`. |

These roles grant no resource actions, shared settings, platform user creation
or shell configuration. An authorized host administrator assigns administrative
roles through Identity or trusted role mappings. Configure environment admission
separately. Use different accounts when operators must be isolated from
tenant administration. Billing and tenant-wide workload suspension remain future work.

## Tenant ownership

A fresh host can explicitly enable [self-service signup](installation.md#self-service-tenant-signup).
For email and password signup, the
host-only `CloudShellInstallationSetup` workflow requires an installation ID
and a trusted delivery callback. It creates one new tenant with a generated ID.
Only completion with a valid emailed code and a suitable password can pin
the assignment. Requesting a code does not reserve a tenant. The first
successful completion closes signup, including across restart.

The verified local Identity user receives `CloudShell.TenantOwner` on that
assignment. The role combines membership and usage administration with
Contributor access across the tenant environment. Use [Tenant console](#open-a-console)
to invite Readers and Contributors, change their roles or suspend them.
The current owner cannot be suspended or reassigned through membership
editing. Ownership changes require the separate transfer operation.
Ownership grants no service directory, platform user creation, shell
configuration or Control Plane administration permission.

Signup uses the existing storage allocator, preparation and installation
lock. An interrupted assignment pins a digest of the tenant ID and either
the verified email or the external login key. Retry with the original
credentials after resolving the failure. A pending administrator installation cannot become a signup or
vice versa. There is no remote bootstrap management API. Launchers do not enable signup.

## External tenant membership

A fresh signup installation can [pin one OpenID Connect issuer and client](installation.md#signup-with-openid-connect).
The host supplies a validated ID token principal to
`CloudShellInstallationSetup.CompleteExternalSignupAsync` or
`IExternalTenantMembership.AcceptExternalAsync`. These server operations
must never accept user-supplied claims. A unique subject and verified
email from the pinned issuer are required. The initial local Identity
record has no password. Its external login key is a digest of the exact
issuer and subject pair. The host rejects a different issuer or client
when loading the assignment. Rotating a client secret does not change it.

An invited person needs the single-use invitation code and the matching
verified email. The link, role and membership commit together. Local
password acceptance is disabled. A matching email alone cannot adopt an
existing account. The same external subject cannot accept multiple
accounts. Email changes do not remap an existing link. The tenant console
shows OpenID Connect as the source and retains the enrollment address.
Existing suspension, role changes and
membership versions apply to the CloudShell principal. External owners
recover credentials with their provider. Owner recovery codes and transfer
with password confirmation apply only to local signup installations.

External owners can transfer to an active, linked Reader or Contributor.
CloudShell requires fresh authentication as the linked owner and explicit
confirmation from the initiating session within five minutes of starting.
A new request or host restart discards pending approval. Changes to either
account's login link or security stamp invalidate the transfer. The existing
transaction demotes the former owner to Reader, promotes the recipient and
invalidates both users' sessions.

For external owner recovery, the provider restores access to the current
owner login. After [migration](#provider-migration) this is the destination
identity. The host calls `IExternalOwnerRecovery` with a challenge carried in
protected OIDC state and the validated identity and authentication time.
Only a fresh proof for the current owner's exact issuer and subject within
ten minutes can rotate that owner's security stamp and membership version.
The host records the outcome in the access audit. Recovery invalidates
earlier CloudShell sessions, pending transfer approvals and concurrent
recovery challenges. It preserves ownership and the existing login link.
A deleted provider account recreated with the same email and a different
subject cannot recover ownership.

The combined host uses a short-lived protected cookie for the provider
proof and a separate application cookie built solely from Identity. It
does not persist provider tokens. A new sign-in checks admission and
suspension. Existing CloudShell sessions follow CloudShell membership
versions. Disabling an account upstream alone does not immediately revoke
an issued session. Suspend the CloudShell member for that purpose.

## Linked sign-in methods

1. After an administrator [enables the additional provider](installation.md#enable-an-additional-sign-in-provider),
   open **Quick settings → Sign-in methods**. For a password account, enter
   your current password. Select **Link another account**.
2. Complete any prompts for the original method, then sign in with the additional provider.
   Check the issuer and email before choosing **Confirm link**. Only link
   accounts you control. Both methods have the same access.
3. Sign back in with your original method or **Sign in with a linked account or a migrated account**.
   To disconnect, choose **Remove linked account**, verify the original
   method and select **Confirm removal**. You can do this even if you have
   lost access to the second account.

The portal uses separate protected OIDC state and callback paths for each
provider. Only the current enrollment provider can redeem invitations. After a successful
lookup both methods use the same local roles, admission and suspension checks.
The portal owns the interactive workflow. No remote management API, CLI or
launcher command can bind a login on someone else's behalf.

On an opted-in signup installation, active members and owners can link one
additional OpenID Connect identity to their own account. The original password
or pinned provider remains required to add or remove a link, recover the owner
or transfer ownership until an explicit [migration](#provider-migration). Linking never merges users, assigns roles or accepts
invitations. Matching email addresses convey no authority.

`ITenantSignInMethods` binds a five-minute request to the browser session,
account, original login, role and security stamp. Starting over or restarting
the host discards pending approval. The additional provider must authenticate
a verified email for review. Identity enforces uniqueness of the login key
derived from issuer, subject and client. The email displayed is a snapshot
at linking time. Confirmation rechecks membership and commits the link
change and session rotation in one transaction. The access audit records the
operation and outcome. Local owners must generate a new recovery code after
a change because codes are bound to the previous security stamp.

Ownership transfer and recovery preserve each account's sign-in methods.
If you suspect compromise, check **Sign-in methods** after recovery and
remove any untrusted link. Suspend a member in CloudShell to block both
methods. Disabling only one upstream account leaves the other usable.

## Provider migration

1. Ask the host administrator to [enable migration](installation.md#enable-provider-migration).
   Keep your current account accessible until you finish.
2. Open **Quick settings → Sign-in methods → Migrate account**. Sign in
   first with your current provider, then with the destination. You can
   migrate directly or use the identity you already linked.
3. Check both issuers and the destination email. Choose **Cancel** to keep
   the current sign-in or **Confirm migration** to replace it.
4. Sign in using **Sign in with a linked account or a migrated account**.
   Check **Sign-in methods** for the current issuer. Your enrollment
   address in the tenant directory stays the same, even when your new
   provider uses another email.

An active OIDC Tenant Owner, Contributor or Reader can move their own
account to the configured second issuer when the host enables migration.
This is a one-way change for an individual account. Password accounts
can still link a provider. Their original password remains required.

`ITenantSignInMethods.BeginMigrationAsync` starts a five-minute challenge.
The source proof must match the existing issuer and subject. The target
must supply a verified email and fresh authentication. An existing link
must match the exact target identity. A login already assigned to another
account cannot be used. The initiating session reviews the target before
confirmation. Starting over or restarting discards unfinished requests.

The Identity transaction checks membership, both login keys and the
security stamp again. It removes the original login, persists a binding
to the destination issuer, client and login key, and rotates the security
stamp and membership version. The user ID, enrollment email, ownership,
roles, group claims and existing grants stay with the same account. The
access audit records `migrate-provider`. Old sessions and outstanding
ownership proofs expire. Owner recovery and transfer require the new
identity. The sole destination login cannot be unlinked.

After the [enrollment switch](installation.md#switch-enrollment-and-retire-the-original-provider),
**Continue with your identity provider** uses the destination. Users still
on the original provider can select **Sign in with the original provider**
until retirement. Pending invitations follow the destination. Acceptance
binds the destination login and membership in the same transaction. New
users do not need a separate migration.

Open **Tenant console → Invitations** to see the active issuer. The Tenant
Owner can refresh this view to check how many accounts still depend on the
original provider. Suspended users and users with only a second login
linked count until they migrate. An unused invitation does not count.
The host checks the records again on retirement. Afterward this view shows
that the original provider has been retired.

## Recover an external owner account

1. On the sign-in page select **Recover tenant owner account**. Restore
   access to your current account with the provider's recovery tools or
   support team. If credentials were compromised, revoke existing sessions
   at the provider as well.
2. Select **Verify owner with your identity provider**. Complete the fresh
   sign-in as the current owner within ten minutes. If a password reset
   opens another browser or takes longer, return to CloudShell and start
   verification again.
3. Sign in again. CloudShell ends the owner's previous CloudShell sessions
   without affecting other members. The recovery callback itself grants no
   session or invitation access. A former owner cannot recover ownership
   after a transfer.

This flow is available on combined hosts provisioned with OpenID Connect.
CloudShell cannot replace a lost provider identity or reset an upstream
password or MFA factor. For local passwords, see [ownership changes](#ownership-changes).

## Ownership changes

Open **Tenant console → Manage ownership** as the current owner. Confirm
that your intended successor can sign in before starting.

For [external tenant membership](#external-tenant-membership), enter the
member's enrollment email and choose **Verify with your identity provider**.
Sign in again with your own linked account. Check the recipient carefully,
then choose **Confirm transfer** or **Cancel**. The former owner retains
Reader access across all tenant resource groups until suspended separately.

The combined host uses `IExternalTenantOwnership` for this flow. The initial
antiforgery-protected POST starts a dedicated OIDC challenge. The callback
verifies the owner's identity without signing in a different account. Only
the initiating session can submit the one-time review. Existing tabs share
that session. If verification expires, start again.

For a local password account, choose the action you need.

- To prepare for account recovery, enter your current password and select
  **Generate recovery code**. Save the code immediately. On the sign-in
  page, choose **Recover tenant owner account**, enter the owner email and
  saved code, and set a new password. Sign in and generate a replacement.
- To transfer ownership, enter the recipient’s email twice and your
  current password under **Transfer
  ownership**, then select **Transfer ownership**. The new owner should
  generate a fresh recovery code.

`ITenantOwnership` is available only on a combined local signup installation.
Ordinary membership editing, account creation and service administration
cannot assign ownership. A local owner must confirm their current password
to transfer to an active, confirmed Reader or Contributor who joined through
this tenant's invitations. The previous owner becomes a Reader with access
across the tenant's resource groups. Suspend that account separately if
access should end. The transaction changes both roles, cancels the owner's
recovery code and rotates both security stamps and membership versions.
Both people must sign in again, including for CLI access.

Local owners can also confirm their password to generate one random 256-bit
recovery code. Only a digest bound to the security stamp is stored in the
tenant's Identity database. Replacing the code invalidates the old one.
Recovery requires the current owner's email and code, changes the password,
clears lockout, consumes the code and invalidates earlier sessions. This
does not grant authority to a different account. No help desk or email-only
override is provided. Keep a code in a password manager before losing access.

The existing [access audit](authentication-and-authorization.md) records
attempts and outcomes for transfer, issuance and recovery without passwords
or codes. Normal startup restores the sole owner from the Identity role
and versioned membership. The original signup account is admitted without a
version only while it is still the owner and has never been rotated.
Back up the Identity database and installation together. Use a single
combined host per signup assignment. These workflows expose no remote
management API or launcher commands.

## Open a console

- **Service administration** at `/administration` shows installation, tenant,
  environment and users. Search by email, identifier or role. **Account lookup**
  at `/administration/support` is available on local Identity hosts to support
  staff with inspection access. Service administration has no resource controls.
- **Tenant console** at `/tenant` lists the current environment’s members.
  On a combined persistent Identity host open **Invitations** at
  `/tenant/invitations`. Choose an email and level. Give the recipient
  the server address and code privately. They can select **Accept invitation**
  from the sign-in page or open `/account/invitation`.
- **Workspace** returns to the portal. Existing host and Control Plane tools
  remain in Settings under their own permissions. Only a privileged Identity
  administrator can assign the new administrative roles in Users.

Navigation hides unavailable consoles. Direct links repeat permission checks.
Tenant administration uses the main portal layout. Service administration
opens in a dedicated layout with a link back to the workspace.
Launchers keep their existing local workspace. They do not gain any access
or a requirement to provision a tenant.

## Usage

Open **Usage** at `/administration/usage` or `/tenant/usage`. Both report
measurements for the current environment only. The summary uses up to
10,000 recent retained samples over the last 24 hours. It counts distinct
reporting resources and groups samples by measurement name and unit.
Average and peak describe those samples. Retention and sampling frequency
affect the results. An empty view means no measurements were available.
Use this view for operations only. Billing needs separate metering.

## Tenant settings

A service administrator with `service.tenants.manage` and directory read
access can open **Tenant settings** in Service administration and pause or
resume local invitations. This affects both issuance and acceptance, including
pending codes. Time limits keep running. Existing users and workloads are
unaffected. The combined host persists the pause under the environment's
private state allocation and audits each change. Tenant administrators
can still cancel pending invitations.

## Directory boundary

[Directory discovery](control-plane-api.md#service-directory-and-tenant-membership)
runs against the bound Control Plane. Each Control Plane serves one environment
and at most one tenant. Only the current environment's members are listed.
A standalone installation lists local accounts for service staff. Configured external
members appear under their configured issuer and subject. CloudShell does
not enumerate an external provider's directory. Local cookie and built-in
bearer entries for the same local ID represent one member. An unresolved
local ID is shown explicitly. Local roles describe assignments and do not
summarize all resource grants.

Remote clients resolve `IAdministrationManager` through the same admitted
connection as other managers. Clients must discard results when the binding
ends and must not infer resource authority from a directory entry. No
cross-tenant directory or billing system is configured by default on the combined host.

## Multiple Control Planes

Register `AddServiceAdministration(destinations)` on the UI host with a
scoped `IDelegatedEnvironmentTokenProvider` and Blazor authentication state.
The host owns the HTTPS addresses and audience profiles. Each unique alias
pins one installation, tenant and environment. These entries never populate
the environment switcher or register additional resource clients.

`IServiceAdministration` requires service directory permission on the host
and at each destination. It obtains credentials for the signed-in caller,
checks the destination identity and sends the pinned context on each operation.
There is no shared administrator credential. Usage and enrollment controls
also require their corresponding permissions on both sides. A failed or
mismatched probe omits that entry and marks the result incomplete. Reports
stay separate even when names repeat across installations. Refresh after an
uncertain write before deciding whether to repeat it.

In the [routed split UI](../samples/SplitHosting/UI/EnvironmentHosting.cs)
add this section alongside the existing environment routes and Keycloak setup.

```json
{
  "CloudShell": {
    "ServiceAdministration": {
      "Destinations": [
        {
          "Id": "alpha-test", "InstallationId": "team", "TenantId": "alpha",
          "EnvironmentId": "test", "BaseAddress": "https://alpha.example.org/",
          "ConnectionProfile": "alpha-control-plane"
        },
        {
          "Id": "beta-test", "InstallationId": "team", "TenantId": "beta",
          "EnvironmentId": "test", "BaseAddress": "https://beta.example.org/",
          "ConnectionProfile": "beta-control-plane"
        }
      ]
    }
  }
}
```

The operator still needs admission to the portal. Map the trusted sign-in
role on the UI host and configure delegated token exchange for each audience.
Each destination must independently admit and authorize the operator.
For whole-host visibility, register every tenant environment and assign the
service role at each one. The list cannot discover unregistered hosts.

Open **Tenants** at `/administration/tenants`. Search by installation, tenant
or environment and select a row to inspect users and usage. Destinations
with persistent local Identity and allocated state storage support
**Pause invitations** and **Resume invitations** for that environment.
Confirm the installation, tenant and environment before applying the change.
This affects enrollment only. It leaves existing workloads and memberships
alone. **Current directory** and **Usage** still refer to the current workspace.
Ordinary service users receive no directory access through the catalog.

## Manage users in Tenant console

Open **Members** and choose **Manage access** beside an invited user.
Assign Reader or Contributor, or suspend access. Assign a level again to
restore a suspended membership. Host-configured identities, other tenants
and administrative accounts are outside this workflow. The directory
identifies suspended members without deleting the local account.

Each change rotates the local security stamp and assigns a new membership
version. Earlier cookies and bearer tokens fail subsequent environment
admission checks even if the original level is restored. Users sign in
again for fresh credentials. Changes do not terminate running workloads
or forcibly close every existing stream.

## Local invitations

`ITenantInvitations` runs on a combined host with persistent built-in
Identity and a tenant. The host checks both tenant permissions. A tenant
administrator can invite a new email as Reader or Contributor for **all
resource groups of this environment**. Reader grants inspection. Contributor
also permits resource and group management. Role mappings outside the
supported permission set prevent delegation. Existing accounts cannot be
adopted or overwritten. External directories retain their own provisioning
workflow.

A pending invitation reserves a local account without credentials, roles or
admission. The administrator receives a one-time code for private delivery.
Only its digest, expiry and access level are stored in the account's Identity
token records. The code expires after 48 hours. Cancel the reservation and
invite again if it expires or the code is lost. Acceptance requires the
matching email and code. Local sign-in also requires a new password.
[External enrollment](#external-tenant-membership) takes the verified
address from the provider. Identity commits the role, group scope,
credentials or login link and membership in one transaction. Cancellation only
applies to pending invitations. The host audits issuance, cancellation and
acceptance without recording the code or email.

Accepted membership applies to the current tenant and environment. The
issuing host restores it on startup and recognizes the local cookie and
enabled built-in bearer issuer. This workflow targets one persistent host.
It does not synchronize caches across replicas. Other destinations still require their own
membership. Keep each environment's Identity database private and isolated.
