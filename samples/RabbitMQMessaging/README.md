# RabbitMQ Messaging Sample

This sample uses a C# launcher AppHost to declare a RabbitMQ broker plus two
application resources:

- `.NET Publisher` uses the .NET `RabbitMQ.Client` package.
- `Java Publisher` uses the RabbitMQ Java client.
- `RabbitMQ` exposes AMQP locally and the RabbitMQ management UI.

Both apps publish JSON events to a fan-out exchange. Each app has its own queue
bound to that exchange, so a message published by either app is delivered to
both app queues.

The sample also emits CloudShell trace spans for HTTP publish requests,
RabbitMQ publish operations, and RabbitMQ consume operations. Trace context is
propagated through RabbitMQ message headers, so Resource Manager can show the
publisher and both consumers as part of the same trace.

The AppHost also uses the standard resource builder identity APIs:
`.WithIdentity(...)`, `.ProvisionIdentityOnStartup()`, and `.Allow(...)`. The
two application resources receive CloudShell identities, and the broker grants
those identities RabbitMQ configure, publish, and consume permissions. The
generated template emits that intent as portable `identity.*` and
`access.grants` attributes so other launcher languages can produce the same
model.

The broker virtual host is RabbitMQ provider configuration declared through
the RabbitMQ resource. The sample opts into CloudShell-managed RabbitMQ
bootstrap credentials and does not pass those credentials to the apps.
RabbitMQ-native workload users and virtual-host permissions remain
provider-owned runtime state reconciled by the RabbitMQ provider from
CloudShell resource-identity grants.

## Prerequisites

- The .NET SDK selected by the repository `global.json`.
- A running Docker engine (`docker info`).
- JDK 17 or newer (`java`, `javac`, and `jar` on PATH), Bash, and `curl`.
- Internet access for NuGet, Maven Central, and the RabbitMQ container image.
- Free ports 5112 (CloudShell), 5678 (AMQP), 15678 (management), 5281 (.NET),
  and 5282 (Java).

The helper restores/builds the .NET launcher and host and builds the Java
artifact automatically. No credential or configuration edits are needed.

## Run

From `samples/RabbitMQMessaging`:

```bash
./cloudshell.sh run
```

In another terminal:

```bash
./cloudshell.sh start-apps
curl "http://localhost:5281/publish?message=hello-from-dotnet"
curl "http://localhost:5282/publish?message=hello-from-java"
curl "http://localhost:5281/messages"
curl "http://localhost:5282/messages"
```

The RabbitMQ management UI is available at `http://localhost:15678`. The
sample declares the `cloudshell_sample` virtual host in `AppHost/appsettings.json`.
`./cloudshell.sh start-apps` starts the broker and then starts both workload
apps. The .NET workload uses `CloudShell.RabbitMQ.Client` to resolve
RabbitMQ-native credentials from its CloudShell resource identity before
creating a normal `RabbitMQ.Client` connection. The Java workload follows the
same protocol directly by requesting a CloudShell resource identity token and
calling the RabbitMQ credential endpoint itself. CloudShell checks the
RabbitMQ grants, materializes the matching broker-native user if needed,
records the request, and returns the username, password, and virtual host
needed by each native RabbitMQ client.

After publishing messages, open the Resource Manager **Traces** view for the
.NET or Java resource to inspect the correlated HTTP, publish, and consume
spans.

The AppHost `appsettings.json` also configures two local development identity
principals, `rabbitmq-operator` and `rabbitmq-reader`, under
`ResourceIdentity:BuiltIn:Users`. `CloudShell.LocalDevelopmentHost` picks those
up through delegated host settings and shows them in Resource Manager Access
control views without putting user accounts in the resource template.

## Broker views and authentication

Open CloudShell at <http://127.0.0.1:5112/resources>, select **RabbitMQ**, and
inspect its Dashboard, Broker, Broker status, and Topology views after
starting the broker.
These views use provider-owned management credentials automatically. This
sample generates a managed bootstrap user, so the external RabbitMQ management
UI does not use `guest`/`guest`. The workload identities receive their own
broker users; bootstrap credentials are not passed to workloads or displayed
in Resource Manager.

For an ordinary username/password broker example, see
[MyServiceBusRabbitMQ](../MyServiceBusRabbitMQ/README.md). Both authentication
modes support the same CloudShell broker views.

## Configuration and cleanup

The endpoint and virtual-host defaults are in `AppHost/appsettings.json`.
Override them with `RabbitMQMessaging__RabbitMQPort`,
`RabbitMQMessaging__ManagementEndpoint`, `RabbitMQMessaging__DotNetEndpoint`,
and `RabbitMQMessaging__JavaEndpoint`. To change the CloudShell port, export
`CLOUDSHELL_CONTROL_PLANE_URL` in both terminals before running the helper;
workload identity, credential, and trace endpoints follow that URL.

Run the two RabbitMQ samples separately or give their CloudShell hosts distinct
ports; both default to 5112. Each keeps launcher state under its own
`.cloudshell/` directory.

Stop workloads before the broker:

```bash
./cloudshell.sh stop-dotnet
./cloudshell.sh stop-java
./cloudshell.sh stop-broker
```

Stop a foreground host with Ctrl+C, or use `./cloudshell.sh stop` for the
background host started by `start`. `./cloudshell.sh reset` deletes sample
state, broker data, and Java build output; use it only when that data is no
longer needed. Keep managed credential state and broker data together: deleting
only one can leave a persisted broker with credentials the host no longer has.
