"""Validate emitted launcher JSON against the provider-neutral tunnel contract."""
import json
from pathlib import Path
import sys


def normalize(value):
    if isinstance(value, dict):
        if "resourceId" in value and "name" not in value and "type" not in value:
            return {"resourceId": value["resourceId"]}
        return {key: normalize(item) for key, item in value.items()}
    if isinstance(value, list):
        return [normalize(item) for item in value]
    return value


def contract(template):
    resources = template["resources"]
    provider = next(r for r in resources if r["type"] == "cloudshell.networking.devTunnel")
    network = next(r for r in resources if r["type"] == "cloudshell.virtualNetwork")
    consumer = next(r for r in resources if r["name"] == "consumer")
    return normalize({
        "allowAnonymous": provider.get("devTunnel", {}).get("allowAnonymous", False),
        "network": network["network"],
        "networkDependencies": network.get("dependsOn", []),
        "discovery": consumer["discovery"],
        "consumerDependencies": consumer.get("dependsOn", []),
    })


if __name__ == "__main__":
    expected = json.loads(Path(__file__).with_name("development-tunnel-parity.json").read_text())
    actual = contract(json.load(sys.stdin))
    if actual != expected:
        raise SystemExit("Tunnel contract mismatch:\n" + json.dumps(actual, indent=2))
    print("Development tunnel parity passed")
