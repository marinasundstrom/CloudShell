namespace CloudShell.Cli;

internal static class HelpText
{
    public const string Text = """
CloudShell CLI

Usage:
  cloudshell login [installation-url] [--context <name>] [--environment <id>] [--no-browser]
  cloudshell whoami [--context <name>]
  cloudshell logout [--context <name>]
  cloudshell environment list [installation-url] [--profile <name>]
  cloudshell context add <name> <installation-url> --environment <id> [--profile <name>]
  cloudshell context list | show | clear
  cloudshell context use <name> | remove <name>
  cloudshell environment use <id>
  cloudshell run [cloudshell.yaml] [--url <url>] [--data-dir <path>] [--host-settings <path>] [--host-project <path>]
  cloudshell control-plane start [--host-project <path>] [--data-dir <path>] [--host-settings <path>] [--url <url>] [--state-dir <path>] [--no-build] [--bearer-token <token>]
  cloudshell control-plane stop [--state-dir <path>]
  cloudshell control-plane status [--state-dir <path>] [--bearer-token <token>]
  cloudshell ui open [--url <url>] [--state-dir <path>]
  cloudshell resource list [--control-plane <url>] [--type <type>] [--class <class>] [--registered <true|false>]
  cloudshell resource show <resource-id> [--control-plane <url>]
  cloudshell resource action execute <resource-id> <action-id> [--control-plane <url>]
  cloudshell lifecycle list [--history] [--control-plane <url>]
  cloudshell lifecycle retry <event-id> [--control-plane <url>]
  cloudshell blob list <container> --endpoint <url> [--prefix <prefix>]
  cloudshell blob upload <container> <name> <file> --endpoint <url> [--content-type <mime>] [--if-match <etag>]
  cloudshell blob download <container> <name> <file> --endpoint <url>
  cloudshell blob delete <container> <name> --endpoint <url> [--if-match <etag>]
  cloudshell template preview <file> [--control-plane <url>] [--mode <mode>]
  cloudshell template apply <template.yaml|template.json> [--review-token <token>] [--control-plane <url>] [--mode <mode>] [--start] [--host-project <path>] [--data-dir <path>] [--host-settings <path>] [--bearer-token <token>]
  cloudshell host names add <host-name> <ip-address> [--hosts-file <path>] [--dry-run]
  cloudshell host names remove <host-name> [--hosts-file <path>] [--dry-run]

Commands:
  login                  Approve in a browser and save a verified context in the OS credential store.
  whoami                 Check the signed-in account at the selected environment.
  logout                 Delete the local interactive credential and context.
  context                Save and select verified destinations. Clear to return to local daemon discovery.
  environment            List admitted environments or switch the active context to another environment.
  lifecycle              Review creation events or retry one incomplete preparation as a Control Plane administrator.
  blob                   Use CLOUDSHELL_BLOB_TOKEN for storage. Upload creates unless --if-match is supplied.
  run                    Run a ResourceTemplate with the foreground local development host.
  control-plane start    Start a local CloudShell Control Plane process and record daemon state.
  control-plane stop     Stop the recorded local Control Plane process.
  control-plane status   Show recorded process and API readiness.
  ui open                Open an already-hosted CloudShell UI in the browser.
  resource list          List resources from the selected Control Plane.
  resource show          Show resource details, endpoints, actions, attributes, and capabilities.
  resource action        Execute a resource action through the Control Plane API.
  template preview       Print proposed graph changes and a review token as JSON.
  template apply         Apply a ResourceTemplate YAML or JSON document through the Control Plane API.
  host names             Add or remove local hosts-file mappings.

Options:
  -h, --help             Show CLI usage without running the command.
  --control-plane        Control Plane base URL. Overrides the active context and recorded daemon state.
  --bearer-token         Bearer token for Control Plane API calls. Defaults to CLOUDSHELL_CONTROL_PLANE_TOKEN, then the active CloudShell profile.
  --host-project         Custom CloudShell host project. Run uses its bundled development host by default.
  --data-dir             Directory for CloudShell host databases and local data files.
  --host-settings        JSON appsettings file to pass through to the launched host.
  --mode                 create-or-update, create-only, or update-existing. Default: create-or-update.
  --no-build             Pass --no-build to dotnet run when starting the host.
  --start                Start the local Control Plane before applying the template.
  --state-dir            Directory for local daemon state. Default: .cloudshell.
  --timeout-seconds      Startup readiness timeout. Default: 60.
  --url                  Local Control Plane URL when starting. Default: http://127.0.0.1:5097.
  --hosts-file           Hosts file path. Defaults to the system hosts file.
  --dry-run              Show the local host-name change without writing the hosts file.
""";
}
