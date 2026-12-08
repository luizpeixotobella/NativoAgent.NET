#!/usr/bin/env bash
# Build server and worker in a new release folder before modifying systemd.
set -Eeuo pipefail
base=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
service=/etc/systemd/system/nativoagent-relay.service
[[ -f "$service" ]] || { echo 'Relay service not installed. Use the full installer.'; exit 1; }
command -v dotnet >/dev/null || { echo '.NET 10 SDK is required.'; exit 1; }
case "$(uname -m)" in x86_64) rid=linux-x64;; aarch64) rid=linux-arm64;; *) echo 'Unsupported architecture'; exit 1;; esac
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
mkdir -p "$stage/server" "$stage/worker"
dotnet publish "$base/src/NativoRelay.Server/NativoRelay.Server.csproj" -c Release -r "$rid" --self-contained true -o "$stage/server"
dotnet publish "$base/src/NativoRelay.Worker/NativoRelay.Worker.csproj" -c Release -r "$rid" --self-contained true -o "$stage/worker"
[[ -x "$stage/server/NativoRelay.Server" && -x "$stage/worker/NativoRelay.Worker" ]] || {
  echo 'Missing published executables. Old service untouched.'; exit 1;
}
release="/opt/nativoagent/releases/v135-$(date +%Y%m%d-%H%M%S)"
sudo mkdir -p "$release"
sudo cp -a "$stage/server" "$stage/worker" "$release/"
sudo chmod -R a+rX "$release"
sudo cp "$service" "$service.agent-v135-backup"
# The original service contains an ExecStart pointing at the previous release. Replace only that command.
temp_unit=$(mktemp)
sudo cat "$service" | sed "s@^ExecStart=.*@ExecStart=$release/server/NativoRelay.Server@" > "$temp_unit"
sudo install -m 644 "$temp_unit" "$service"
rm -f "$temp_unit"
sudo systemctl daemon-reload
if ! sudo systemctl restart nativoagent-relay.service || \
   ! curl -fsS --max-time 6 http://127.0.0.1:6060/api/health | grep -q '1.3.5-native-agent-preview'; then
  echo 'New Relay failed health check. Restoring previous unit.'
  sudo cp "$service.agent-v135-backup" "$service"
  sudo systemctl daemon-reload
  sudo systemctl restart nativoagent-relay.service || true
  exit 1
fi
# Update only if Worker user service exists; otherwise guide manual execution.
if [[ -f "$HOME/.config/systemd/user/nativoagent-worker.service" ]]; then
  backup="$HOME/.config/systemd/user/nativoagent-worker.service.agent-v135-backup"
  cp "$HOME/.config/systemd/user/nativoagent-worker.service" "$backup"
  sed "s@^ExecStart=.*@ExecStart=$release/worker/NativoRelay.Worker@" "$backup" > "$HOME/.config/systemd/user/nativoagent-worker.service"
  systemctl --user daemon-reload
  systemctl --user try-restart nativoagent-worker.service || true
fi
echo 'v1.3.5 Chat Agent Relay/Worker installed; original files, chat sessions and tokens retained.'
echo 'Existing project configuration is preserved; restart a manually launched Worker with the new release binary.'
