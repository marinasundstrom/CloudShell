# CloudShell website maintenance

The files in this directory are short, user-facing website content. They are deliberately separate from the project documentation in `docs/`. Pull requests and pushes validate the DocFX build through `.github/workflows/website.yml`; publishing is a separate, manual action through `.github/workflows/pages.yml`.

## Build and preview

```bash
dotnet tool restore
dotnet docfx docfx.json
python3 -m http.server 8097 --directory _site
```

Open `http://127.0.0.1:8097`. Check the landing page in both light and dark modes before publishing.

## Publish

Run the **Publish website** workflow manually in GitHub Actions after the site changes have been reviewed. Repository pushes do not publish the website.

## Screenshot conventions for the whole site

Keep the main navigation collapsed to the icon rail by default. Expand it only
when menu labels or a navigation path are part of the example. The compact
resource list belongs to the Resources workspace. Keep it visible to show how
to switch resources in place. Use **Hide resources** when a single pane needs
the space and **Show resources** to restore the list.

Use a fresh local sample, English, the light product theme and the pixel density listed below.
Wait for stable health and layout. Dismiss notifications and check for secrets,
private endpoints, account details and unrelated resources before publishing.

## Reproduce the workspace tour

1. Run the Application Topology host with the command below. Start Settings,
   Secrets, API, Frontend and SQL Server. Wait for healthy application checks.
2. Use Chrome for Testing at 1600 × 1000 CSS pixels, 2× device scale, 100%
   zoom and **Compact** density. Collapse main navigation. Keep the resource
   list at its default width and the dashboard at the top.
3. Open `/resources/application.dotnet-app%3Aapplication-topology-api` and
   capture the full viewport as `images/showcase-workspace-api.png`. Repeat
   with the URL ending in `-frontend` for `images/showcase-workspace-frontend.png`.
   Open `/resources/application.sql-server%3Aapplication-topology-sql-server`
   for `images/showcase-workspace-sql-server.png`. Keep Dashboard selected
   with the Databases card showing one registered database.
   Confirm the heading, highlighted row and relationship diagram all match
   the intended resource. All three PNGs should be 3200 × 2000.
4. Verify the panel links run horizontally from Dashboard through Configuration
   on all three images. If only a dropdown appears, widen the viewport, keeping
   the 8:5 ratio. Refresh all three together so the list stays aligned.
5. Request trace, Replicas and Dependencies use the .NET trace, SignalR replica
   map and RabbitMQ graph crops from the resource guides. Update each shared
   asset once and review it in both places.
6. Check the API, Frontend and SQL Server buttons, arrow keys, Home and End, full-size
   links, mobile crops and alternative text in light and dark site themes.

## Reproduce the tablet and phone guide

The [workspace guide](workspace.md) reuses the desktop API image above.
For the two smaller screens, open the same API route with Playwright touch
emulation enabled. In **Quick settings → Density**, select **Comfortable**.
Close settings and wait for both health checks. Capture the full viewport.

| File in `images/` | CSS viewport | Device scale | PNG pixels | State |
| --- | --- | --- | --- | --- |
| `showcase-tablet-panels.png` | 1180 × 820 | 2× | 2360 × 1640 | Landscape, default list width, Dashboard menu open with all 11 entries |
| `showcase-phone-api.png` | 390 × 844 | 3× | 1170 × 2532 | Mobile emulation, menu closed, Status above Endpoints |

Density can persist across sessions. Confirm **Compact** before refreshing
the desktop images. Keep the smaller screens in the guide only.

## Reproduce resource guide screenshots

Resource guide images are feature crops, not full application screenshots. Each crop should retain enough CloudShell context to identify the surface while making the resource-specific capability the dominant subject.

### Capture record for Preview 6

The five guide images below were captured on 2026-12-15 from local samples
at commit `365c127e2` with Playwright and Chrome for Testing. Files live in
`images/`. The trace, replica map and dependency graph also fill the 8:5
landing-page tour frame. The database and queue tables only appear in guides.

| PNG | Sample and route | Viewport (CSS px) | Clip (x, y, width, height) | Scale | PNG pixels |
| --- | --- | --- | --- | --- | --- |
| `resource-dotnet-trace.png` | Application Topology · `/telemetry/traces` | 1360 × 1050 | 62, 160, 1296, 810 | 2× | 2592 × 1620 |
| `resource-container-app-replicas.png` | SignalR Container App · `/environment` | 1280 × 1200 | 372, 429, 760, 475 | 3× | 2280 × 1425 |
| `resource-rabbitmq-graph.png` | RabbitMQ Messaging · `/resources/graph` | 1280 × 800 | 432, 290, 640, 400 | 4× | 2560 × 1600 |
| `resource-rabbitmq-topology.png` | RabbitMQ Messaging · `/resources/application.rabbitmq%3Arabbitmq/topology` | 1280 × 800 | 341, 61, 939, 440 | 2× | 1878 × 880 |
| `resource-sql-server-databases.png` | Application Topology · `/resources/application.sql-server%3Aapplication-topology-sql-server/databases` | 1280 × 800 | 341, 61, 939, 340 | 2× | 1878 × 680 |

Coordinates start at the viewport's top left at 100% browser zoom, without
scrolling. Both map clips use the default fitted layout with the navigation
expanded outside the frame. Leave implicit resources and network topology
unchecked on the dependency graph. Center all four nodes and three edges.
For both tables, collapse navigation and leave the compact list at its default
width. Frame the active pane from its header through the last row.

Capture directly at device resolution. For example, with a Playwright Chromium
`browser` and the running Application Topology sample on port 5104, run this
after SQL Server starts.

```js
const page = await browser.newPage({
  viewport: { width: 1280, height: 800 }, deviceScaleFactor: 2,
  locale: 'en-US', colorScheme: 'light'
})
await page.goto('http://127.0.0.1:5104/resources/application.sql-server%3Aapplication-topology-sql-server/databases')
await page.getByText('application_topology', { exact: true }).first().waitFor()
await page.mouse.move(1, 1)
await page.screenshot({
  path: 'images/resource-sql-server-databases.png', scale: 'device',
  clip: { x: 341, y: 61, width: 939, height: 340 }
})
```

Never enlarge a low-resolution capture. If the layout changes, reframe around
the feature and update this record in the same commit. Check the full-size PNG
and the built pages in both site themes at desktop widths of 1440 and 1920
and a phone width of 390. Verify the captions, alt text and full-size links.

### Sample commands

For the RabbitMQ images:

```bash
cd samples/RabbitMQMessaging
./cloudshell.sh run-no-auth
# In another terminal in the same directory
./cloudshell.sh start-apps
curl -fsS 'http://localhost:5281/publish?message=site-check'
curl -fsS 'http://localhost:5282/publish?message=site-check'
```

Wait for the broker and both publishers to show green. In **Topology**, select
**Queues** and verify two running queues, eight exchanges and four bindings
in `cloudshell_sample`. During this capture the initial broker configuration
failed. Once the management endpoint responded, we ran
`./cloudshell.sh reconcile-access`, stopped and started the .NET publisher,
then verified both publish requests returned HTTP 202.

For the container replica image, run `dotnet run --project samples/SignalRContainerApp/CloudShell.SignalRContainerApp.csproj --no-launch-profile --urls http://127.0.0.1:5094`. Start **SignalR API** and **SignalR Frontend**, and wait until the Environment summary reports 7 resources, 1 deployment record, 1 replica group, and 0 replica issues. If the map composition changes, use its zoom controls to keep all three replica nodes visible before capturing.

For the workspace, SQL Server and .NET trace images:

```bash
dotnet run --project samples/ApplicationTopology/Host -- --urls http://127.0.0.1:5104
```

For the database image, start **SQL Server**, wait for its state to become **Running**, open **Databases**, and dismiss or wait out transient notifications before capturing. The declared database remains useful even when provider observation reports no additional state.

For the .NET trace, start API and Frontend, request
`http://localhost:5218/upstream/fallback` and filter traces by
`upstream/fallback`. Open the eight-span request and select
`api.intentional-failure` (error 3 of 3). Keep the request summary, failed
GET and successful GET /message visible together.

## Raven highlighting

The DocFX template registers `raven`, `rvn`, and `rav` code fences using
`site-template/public/raven-language.js`, vendored from Raven's shared browser
lexer. Refresh it alongside Raven grammar changes; retain `Raven-LICENSE.txt`.
Both backtick names and `@`-escaped keywords render as whole identifiers.

Validate the registered lexer after a site build with
`node site-template/test-highlighting.mjs`.
