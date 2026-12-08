#!/usr/bin/env bash
# Scoped agent configuration; never silently grants shell access or network access.
set -Eeuo pipefail
service_conf=/etc/nativoagent/service.env
worker_conf="$HOME/.config/nativoagent/worker.env"
[[ -f "$worker_conf" ]] || { echo 'First configure the Worker (Control Center option 2).'; exit 1; }
sudo test -f "$service_conf" || { echo 'Relay config is missing. Install the Relay first.'; exit 1; }
device=$(sed -n 's/^NATIVO_RELAY_DEVICE=//p' "$worker_conf" | tail -n1)
[[ "$device" =~ ^[a-zA-Z0-9_-]{1,48}$ ]] || { echo 'Invalid Worker device name.'; exit 1; }
echo "Agent mode - Worker: $device"
echo 'Choose a narrow project source folder. Never select all of ~/.openclaw or your home directory.'
read -r -p 'Absolute project source directory: ' project
[[ "$project" = /* && -d "$project" ]] || { echo 'Directory must already exist and be absolute.'; exit 1; }
project=$(realpath -e "$project")
[[ "$project" != / && "$project" != "$HOME" ]] || { echo 'A narrow project folder is required.'; exit 1; }
read -r -p "Allow READ/LIST within $project? Type YES: " consent
[[ "$consent" == YES ]] || { echo 'Nothing changed.'; exit 0; }
read -r -p 'Allow edits with file backups? Type YES: ' writes
read -r -p 'Allow build/test commands? They execute project code. Type YES: ' builds
write_mode=off; [[ "$writes" == YES ]] && write_mode=on
build_mode=off; [[ "$builds" == YES ]] && build_mode=on
replace_setting() {
  local key=$1 value=$2 file=$3
  local scratch
  scratch=$(mktemp)
  awk -v key="$key" -v value="$value" 'BEGIN { seen=0 } $0 ~ "^"key"=" { if (!seen) print key"="value; seen=1; next } { print } END { if (!seen) print key"="value }' "$file" > "$scratch"
  cat "$scratch" > "$file"
  rm -f "$scratch"
}
cp "$worker_conf" "$worker_conf.agent-v12-backup"
chmod 600 "$worker_conf.agent-v12-backup"
replace_setting NATIVO_AGENT_PROJECT_ROOT "$project" "$worker_conf"
chmod 600 "$worker_conf"
# The system service file is root-owned. Stage edits without exposing credentials to stdout.
scratch=$(mktemp)
chmod 600 "$scratch"
sudo cat "$service_conf" > "$scratch"
sudo cp "$service_conf" "$service_conf.agent-v12-backup"
replace_setting NATIVO_AGENT_MODE on "$scratch"
replace_setting NATIVO_AGENT_DEVICE "$device" "$scratch"
replace_setting NATIVO_AGENT_ALLOW_WRITE "$write_mode" "$scratch"
replace_setting NATIVO_AGENT_ALLOW_BUILD "$build_mode" "$scratch"
replace_setting NATIVO_AGENT_MAX_CALLS 8 "$scratch"
sudo install -m 600 "$scratch" "$service_conf"
rm -f "$scratch"
sudo systemctl restart nativoagent-relay.service
echo 'Agent Mode configured. Restart the Worker to load the project root.'
echo 'Normal chat remains text-only. Start an explicit task with /agent in mobile chat.'
echo 'Build tools are NOT a sandbox: only enable for projects you trust.'
