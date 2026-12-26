# Blink

Control a smart LED individually or turn a room of lights on and off together. A light keeps its state until its next command or restart. The operator sees the device's reported state and the command ID that caused it. **Blink** briefly pulses the LED and restores its previous state.

| Component | Role |
| --- | --- |
| AppHost | Declares the registry, broker, service and private development tunnel in CloudShell. |
| Device | Enrolls with a stable subject, sends a heartbeat every 30 seconds, and consumes commands on its assigned endpoint. |
| Contracts | Defines the command, group publication, completion and reported-state contracts in Raven. |
| Broker | Hosts a local password-protected MQTT listener. Both application processes use the MyServiceBus MQTT package. |
| Service | Exposes device inventory, the blink operation, the SignalR hub and the web app. |
| Client / Mobile | Shares one Blazor component between interactive server rendering and native Android and Mac Catalyst BlazorWebViews. |

## Run locally

Use .NET 11 and sibling checkouts of CloudShell and MyServiceBus. Until the MQTT package is published, restore the staged package from the MyServiceBus checkout. From this directory:

```sh
bus_repo="$(cd ../../../MyServiceBus && pwd)"
(
  cd "$bus_repo"
  for project in MyServiceBus.Abstractions MyServiceBus MyServiceBus.Mqtt; do
    dotnet pack "src/$project" -c Release -o artifacts/packages
  done
)
dotnet restore Blink.slnx --source "$bus_repo/artifacts/packages" --source https://api.nuget.org/v3/index.json
dotnet build Blink.slnx --no-restore

export BLINK_REGISTRY_SECRET="$(openssl rand -hex 32)"
export BLINK_ENROLLMENT_TOKEN="$(openssl rand -hex 32)"
export BLINK_MQTT_PASSWORD="$(openssl rand -hex 32)"
export BLINK_OPERATOR_KEY="$(openssl rand -hex 32)"

./cloudshell.sh start
./cloudshell.sh services
dotnet run --no-build --project Device
```

Open [the web app](http://localhost:7281), enter the value of `BLINK_OPERATOR_KEY`, and connect. Select **On** beside the enrolled device. The simulator prints `LED on` and the row displays **On · changed** after the MQTT report arrives. Select **On** again to see **On · unchanged**, or **Off** to turn the light off. The service returns HTTP 202 after sending a command. A matching report confirms the observed state. Blink commands have a separate completion event. Offline devices can miss a command because this transport uses live MQTT subscriptions and QoS 0.

The [CloudShell dashboard](http://127.0.0.1:7285) shows the resources. To stop the sample, stop the device with Ctrl+C and run `./cloudshell.sh stop`. Use a consistent `BLINK_NAME` for repeated enrollments, or set a different one for each additional simulator.

## Two devices and two service instances

With the first device running, start a second simulator in a shell with the same enrollment token and broker password. Give each simulator a distinct name.

```sh
BLINK_GROUP=workbench BLINK_NAME=workbench-two dotnet run --no-build --project Device
```

Run `./cloudshell.sh scale-out`. Open the [first operator view](http://localhost:7281) and the [second operator view](http://localhost:7282). Connect both and refresh the device lists. Turn on the first light from one view. Only its output should change. Both views should show the same device report and command ID. Repeat from the second view with the other device. Choose **Group on** and **Group off** to set all lights in the room. One group publication carries a common command ID. Each row shows the last completion received from that device. Start a simulator with `BLINK_GROUP=hallway` to see a second group and verify that a workbench group command leaves the hallway LED alone. **Blink group** sends a short identifying pulse.

Group membership comes from the registry's `ledGroup` device property. The service takes one registry snapshot and sends one typed message to the group's MQTT topic. The message names the eligible device IDs at dispatch time, so a stale subscription cannot add a device to the command. Each addressed member publishes its own confirmation with its ID, observed state, and whether the output changed. The HTTP receipt identifies intended recipients. A disconnected member can appear in that receipt without producing a report.

Each service reads the same registry and can send to any device. The device subscribes to its named MQTT endpoint and the group topic. Its reports go to contract topics, which fan out to both services. Each service then broadcasts to its own SignalR clients. The device has no dependency on the service instance that accepted the HTTP request. This walkthrough uses one broker and one registry. It demonstrates application scale-out, and leaves broker high availability and durable delivery to a separate deployment design.

## Raspberry Pi

Deploy one device agent per Pi from the CloudShell host. Use 64-bit Raspberry Pi OS with SSH enabled. The deployer needs SSH key access to the Pi. Each Pi needs SSH key access back to the CloudShell host for the registry and MQTT connections. Both connections stay on the LAN.

On each Pi, configure an SSH alias in the deployment user's `~/.ssh/config`. Substitute the CloudShell host's LAN hostname and SSH username.

```sshconfig
Host blink-host
    HostName cloudshell.local
    User your-host-user
```

Run `ssh blink-host true` once on the Pi to verify the host key and authentication. Enable its user services at boot with `sudo loginctl enable-linger "$(id -un)"`. For physical output, give this user access to the GPIO device on the Pi.

From the Blink directory on the host, start the CloudShell services and use the same exported `BLINK_ENROLLMENT_TOKEN` and `BLINK_MQTT_PASSWORD` as the running sample. Give each light a unique, stable name. For example, two workbench lights and one hallway light can be deployed as follows:

```sh
BLINK_GPIO=17 ./deploy-pi.sh pi@bench-left.local bench-left workbench
BLINK_GPIO=17 ./deploy-pi.sh pi@bench-right.local bench-right workbench
./deploy-pi.sh pi@hall.local hall hallway
```

The deployer publishes a self-contained Linux ARM64 agent, copies it over SSH, and installs two systemd user services. One maintains the SSH forwards for ports 7280 and 7283. The other enrolls the light and consumes MQTT commands. Use the BCM pin number for an attached active-high LED with its series resistor. Omit `BLINK_GPIO` to use console output, as in the hallway example. Rerun the same deployment command to update that Pi.

Refresh the operator's device list to verify enrollment. On the Pi, use `journalctl --user -u blink-link -u blink-device -f` to follow the connection and light reports. To take a Pi out of service, run `systemctl --user disable --now blink-device blink-link` on it.

## Remote clients

Sign in with `devtunnel user login` on the CloudShell host. In the dashboard open **blink-remote** and choose **Start tunnel**. Its HTTPS endpoint forwards the web page, API and SignalR hub through the same port. Open that URL and sign in to use the web client remotely.

For the Android client, install the .NET 10 SDK, the MAUI Android workload and Android SDK. Run the following in the **Mobile** directory, which selects the mobile SDK:

```sh
dotnet build -t:Run -f net10.0-android
```

On an Apple silicon Mac with the .NET 10 Mac Catalyst and MAUI workloads and the Xcode version required by the workload, launch the same panel in a native Mac window from **Mobile**:

```sh
dotnet build -t:Run -f net10.0-maccatalyst26.0 -r maccatalyst-arm64
```

Enter the tunnel HTTPS URL, operator key and a connect-scoped tunnel token. On the host, run `devtunnel list` to find the connected tunnel and `devtunnel port list <tunnel-id>` to verify port 7281. Use the full tunnel ID from the list, including its region, with `devtunnel token <tunnel-id> --scope connect`. Use the HTTPS URL shown by CloudShell. The app sends the connect token in the tunnel authorization header on both HTTP and SignalR connections. Credentials stay in the current view. [Microsoft dev tunnels access](https://learn.microsoft.com/azure/developer/dev-tunnels/security)

## Messaging and registry boundaries

Device Registry owns identity, enrollment, inventory and heartbeat state. The API lists active Blink devices and verifies the target on each command. The device consumes direct commands on `queue:blink-{deviceId}` and group commands on the `blink-group-{group}` event entity. It publishes `LedStateReported` after a set-state command and `BlinkCompleted` after restoring the previous output following a pulse. A heartbeat also records the last reported persistent state in the registry, so a newly connected operator has an initial reading. On process restart the LED initializes off.

| API operation | Effect |
| --- | --- |
| `GET /api/devices` | Read active devices, group membership, presence and last reported state. |
| `PUT /api/devices/{id}/state` | Set one light with `{"isOn":true}` or `{"isOn":false}`. |
| `PUT /api/groups/{group}/state` | Publish one group command with the same JSON body. |
| `POST /api/devices/{id}/blink` or `POST /api/groups/{group}/blink` | Pulse a single light or a group. |

API requests and the `/hubs/blink` SignalR connection require the `X-Blink-Key` header. The demonstration uses a shared broker credential, independently addressable service instances, and one live device process per registry ID. The operator key authorizes control of the whole sample fleet.
