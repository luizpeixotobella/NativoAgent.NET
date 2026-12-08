#!/usr/bin/env bash
set -Eeuo pipefail
conf="$HOME/.config/nativoagent/worker.env"
[[ -f "$conf" ]] || { echo 'Worker configuration not found. Run setup-worker.sh.'; exit 1; }
echo 'Native mode gives the authenticated agent the signed-in user shell, without per-command prompts.'
read -r -p 'Enable native mode? Type YES: ' confirm
[[ "$confirm" == YES ]] || { echo 'No changes made.'; exit 0; }
umask 077
temp=$(mktemp "${conf}.XXXXXX")
trap 'rm -f "$temp"' EXIT
awk '!/^NATIVO_REMOTE_(SHELL|APPROVAL)=/' "$conf" > "$temp"
printf '%s\n' 'NATIVO_REMOTE_SHELL=on' 'NATIVO_REMOTE_APPROVAL=off' >> "$temp"
chmod 600 "$temp"
mv -f "$temp" "$conf"
systemctl --user try-restart nativoagent-worker.service || true
echo 'Native mode enabled. Relaunch any manually started Worker.'
