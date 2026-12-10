# Development tunnels

This C# launcher declares a local website, a development-tunnel network with a public mapping backed by Microsoft Dev Tunnels, and a consumer that explicitly discovers that mapping.
It requires .NET 11 and an installed Microsoft `devtunnel` CLI authenticated with
`devtunnel user login` on the machine running the Control Plane. The CLI's secure
credential cache is used; credentials do not belong in this sample's template.

From `AppHost`, run `dotnet run -- --run`. Use `dotnet run` without arguments
to export the template without starting a host or tunnel. The local development distribution must contain
the Dev Tunnels provider. In Resource Manager:

1. Start `website` (local endpoint `http://localhost:5281`).
2. Invoke **Reconcile endpoint mappings** on `remote-access` to start the tunnel.
3. Open the observed public URL from the website/network endpoint details.
4. Start `consumer` after the mapping is available. Its discovery configuration
   contains `services__remote-website__https__0`. Open `http://localhost:5282/remote`
   to call the selected public endpoint.

Authenticated tunnel access is the default and works for signed-in browser users.
The sample consumer does not implement Dev Tunnels token authentication. To test
service-to-service forwarding of this non-sensitive hello endpoint, explicitly set
`DevelopmentTunnels:AllowAnonymous` to `true` in the AppHost settings, reapply the
graph, reconcile the network, and restart the consumer. This exposes the website to
anyone with the URL. Target-application authentication remains independent.

No tunnel is created by template export or graph persistence. Network
reconciliation explicitly starts a temporary CLI session. Host shutdown stops
owned sessions; removal of the mapping/provider/target stops its session during
cleanup. Restart the consumer after a new tunnel address is assigned. External
service access is not part of routine CI; use a browser on another device/network
for the live public-reachability check.

The adapter supports local HTTP(S) origins, temporary sessions, and attaching
existing reserved tunnels. It does not configure tenant ACLs, forward remote-host
targets, or supply machine tokens. Process liveness is observed; it is not an
authoritative relay-connectivity health probe. The resource creation wizard also
supports this flow. See [Development tunnels](../../docs/resources/development-tunnels.md)
for access policy, reserved URLs, UI creation, and provider extension contracts.
