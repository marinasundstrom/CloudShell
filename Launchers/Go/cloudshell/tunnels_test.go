package cloudshell

import "testing"

func TestTunnelChoices(t *testing.T) {
	r := (&App{}).AddDevTunnels("sharing").WithReservedURL("my-shell.euw").WithPublicAccess().WithRestrictedAccess()
	config := r.build()["tunnel"].(map[string]any)
	if config["urlMode"] != "reserved" || config["access"] != "restricted" || config["reservationId"] != "my-shell.euw" {
		t.Fatal(config)
	}
	r.WithTemporaryURL()
	if r.build()["tunnel"].(map[string]any)["reservationId"] != "" {
		t.Fatal("reservation retained")
	}
}

func TestHostSettingsReachForegroundHost(t *testing.T) {
	options := OptionsFromArgs([]string{"--host-project", "/host/app.csproj", "--host-settings", "/settings/remote.json"})
	_, args, err := buildHostRunCommand(options, "http://localhost:5000")
	if err != nil {
		t.Fatal(err)
	}
	for i, arg := range args {
		if arg == "--CloudShell:HostSettingsPath" && args[i+1] == "/settings/remote.json" {
			return
		}
	}
	t.Fatal(args)
}
