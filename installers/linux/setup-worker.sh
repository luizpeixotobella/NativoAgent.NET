#!/usr/bin/env bash
# User-level Worker with separate private credentials. Service never exposes 6060 beyond loopback.
set -Eeuo pipefail
umask 077
[[ $(id -u) -ne 0 ]] || { echo 'Run as the normal account which should own the worker.' >&2; exit 1; }
ask(){ local q="$1" def="${2:-}" answer; read -r -p "$q${def:+ [$def]}: " answer; printf '%s' "${answer:-$def}"; }
yes(){ local q="$1" d="${2:-n}" a; read -r -p "$q [y/N]: " a; a="${a:-$d}"; [[ ${a,,} == y || ${a,,} == yes ]]; }
[ -e /etc/nativoagent/service.env ] || { echo 'Install the Relay first.' >&2; exit 1; }
[[ -d /opt/nativoagent/releases ]] || { echo 'No installed releases found.' >&2; exit 1; }
current=$(ls -1d /opt/nativoagent/releases/* 2>/dev/null | sort | tail -n1)
[[ -x "$current/worker/NativoRelay.Worker" ]] || { echo 'Worker binary missing; rerun Install/Upgrade.' >&2; exit 1; }
# Do not echo the token. The server config is owned by root and needs a single privileged read.
worker_token=$(sudo sed -n 's/^NATIVO_RELAY_WORKER_TOKEN=//p' /etc/nativoagent/service.env | head -n1)
[[ ${#worker_token} -ge 32 ]] || { echo 'Relay worker token missing.' >&2; exit 1; }
mkdir -p "$HOME/.config/nativoagent" "$HOME/.config/systemd/user"
chmod 700 "$HOME/.config/nativoagent"
project_dir=$(ask 'Projects directory' "$HOME/Projects")
device=$(ask 'Worker device name' "$(hostname | tr -cd '[:alnum:]_- ' | tr ' ' '-' | cut -c1-48)")
[[ $device =~ ^[a-zA-Z0-9_-]{1,48}$ ]] || { echo 'Invalid device name.' >&2; exit 1; }
shell_mode=off
allowlist=''
if yes 'Enable remote shell? Local approvals are required for every command' n; then
  shell_mode=on
  allowlist=$(ask 'Permitted persistent executable names separated by ;' '')
fi
cat > "$HOME/.config/nativoagent/worker.env" <<EOF
NATIVO_RELAY_URL=http://127.0.0.1:6060
NATIVO_RELAY_WORKER_TOKEN=$worker_token
NATIVO_RELAY_DEVICE=$device
NATIVO_PROJECTS_DIR=$project_dir
NATIVO_REMOTE_SHELL=$shell_mode
NATIVO_REMOTE_APPROVAL=on
NATIVO_BG_ALLOWLIST=$allowlist
EOF
chmod 600 "$HOME/.config/nativoagent/worker.env"
cat > "$HOME/.config/systemd/user/nativoagent-worker.service" <<EOF
[Unit]
Description=NativoAgent Worker (headless user session, outbound loopback)
After=default.target
[Service]
Type=simple
EnvironmentFile=%h/.config/nativoagent/worker.env
ExecStart=$current/worker/NativoRelay.Worker
Restart=on-failure
RestartSec=5
NoNewPrivileges=true
[Install]
WantedBy=default.target
EOF
chmod 644 "$HOME/.config/systemd/user/nativoagent-worker.service"
echo 'A systemd user service cannot display local confirmation prompts.'
echo 'Therefore jobs needing local approval (shell, click/fill, persistent processes) will need a terminal-based interactive Worker instead.'
if yes 'Enable non-interactive Worker to start at user login?' y; then
  systemctl --user daemon-reload
  systemctl --user enable --now nativoagent-worker.service
  echo 'User Worker enabled. Login required; linger was not enabled.'
else
  systemctl --user disable --now nativoagent-worker.service 2>/dev/null || true
  echo 'Worker configured but not enabled.'
fi
echo 'For interactive approvals, stop the user service and run the desktop Worker launcher.'
launcher="$HOME/.local/bin/nativoagent-worker-interactive"
mkdir -p "$(dirname "$launcher")"
cat > "$launcher" <<EOF
#!/usr/bin/env bash
set -Eeuo pipefail
while IFS= read -r line; do
  if [[ \$line =~ ^NATIVO_[A-Z0-9_]+= ]]; then export "\$line"; fi
done < "\$HOME/.config/nativoagent/worker.env"
exec "$current/worker/NativoRelay.Worker"
EOF
chmod 700 "$launcher"
echo "Interactive launcher: $launcher"

if yes 'Download Chromium browser for Worker browser automation? (optional, large download)' n; then
  source_dir=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
  dotnet_cmd=$(command -v dotnet || printf '%s' "$HOME/.dotnet/dotnet")
  "$dotnet_cmd" run --project "$source_dir/tools/NativoAgent.BrowserBootstrap/NativoAgent.BrowserBootstrap.csproj" --configuration Release || echo 'Chromium installation failed; other Worker features are available.'
fi
