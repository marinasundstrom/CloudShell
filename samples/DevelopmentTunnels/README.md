# Development tunnels

This C# launcher declares two local websites, a development-tunnel network with two public mappings backed by Microsoft Dev Tunnels, and a consumer that explicitly discovers that mapping.
It requires .NET 11 and an installed Microsoft `devtunnel` CLI authenticated with
`devtunnel user login` on the machine running the Control Plane. The CLI's secure
credential cache is used; credentials do not belong in this sample's template.

From `AppHost`, run `dotnet run -- --run`. Use `dotnet run` without arguments
to export the template without starting a host or tunnel. The local development distribution must contain
the Dev Tunnels provider. In Resource Manager:

1. Start `website` and wait until `http://localhost:5281` responds with
   `Hello from a local CloudShell website.` The process can be running while
   its first build/startup is still completing. This sample disables hot reload
   to keep the forwarding check independent of `dotnet watch`.
2. Start `secondary` and wait for `http://localhost:5283` to respond too.
   Use **Start tunnel** on the `remote-access` dashboard to host both mappings.
3. Open the observed public URL from the website/network endpoint details.
   The expanded **Resources** list and website **Dashboard → Endpoints** show
   both the local URL and the tunnel URL as hyperlinks with copy buttons.
   **Public** describes the address's reachability, not anonymous access.
   The compact sidebar and narrow-screen inventory omit endpoint columns;
   open the resource dashboard to see its addresses.
4. **Stop tunnel** withdraws both URLs but keeps both websites running and preserves
   their mappings. Start again to get fresh temporary addresses.
5. Start `consumer` after the mapping is available. Its discovery configuration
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

## Applying to an existing development host

Run these commands from this sample's `AppHost` directory. Build before exporting
so build warnings do not get mixed into the YAML output:

```sh
dotnet build
dotnet run --no-build > /tmp/development-tunnels.yaml
cloudshell template apply /tmp/development-tunnels.yaml --control-plane http://localhost:5117
```

Replace the Control Plane URL with your host's address. The destination must
register `UseDevTunnels()` and allow local project paths. The project path in the
template belongs to the machine running the Control Plane; copying this template
to another machine does not copy the website source. CLI login must belong to the
same OS account that runs the Control Plane. If the CLI is outside that process's
PATH, configure `DevTunnels:ExecutablePath` with its absolute path.

Applying saves the definition; it does not activate the tunnel. Follow the
target/start and tunnel/start steps above after applying.

## Troubleshooting

- **Local URL does not respond:** inspect the website's console logs and wait for
  `Now listening on`. A tunnel cannot make an unavailable local server respond.
- **Tunnel reconciliation fails:** inspect the network's Activity view for the
  sanitized reason; confirm `devtunnel user show` succeeds on the execution host.
- **Sign-in redirect or unauthorized response:** expected for restricted access
  without provider credentials. CLI sign-in does not authenticate a browser or
  the sample consumer automatically.
- **502 from the tunnel:** check the local URL first, then retry after the website
  is listening. An observed tunnel URL confirms a hosted session, not application
  readiness.
- **URL disappeared:** the CLI session ended or its mapping was removed. Reconcile
  again and use the new observed URL; temporary URLs are not stable identifiers.

If local startup stalls inside filesystem watcher registration, try launching the
host with `DOTNET_USE_POLLING_FILE_WATCHER=1`. This worked around a macOS watcher
stall during the live check; it is not normally required for tunneling.

The [live verification record](../../docs/resources/development-tunnels.md#live-sample-verification)
records the tested CLI version, authenticated forwarding, UI projection, cleanup,
and scenarios that still need separate testing.
