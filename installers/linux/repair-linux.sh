#!/usr/bin/env bash
set -Eeuo pipefail
printf '\nNativoAgent Linux Repair - preserves data, workspaces and models\n'
[[ $(id -u) -ne 0 ]] || { echo 'Run as a normal user.' >&2; exit 1; }
sudo test -r /etc/nativoagent/service.env || { echo 'Missing service configuration; reinstall to restore it.'; exit 1; }
if ! systemctl list-unit-files nativoagent-relay.service --no-legend 2>/dev/null | grep -q nativoagent-relay; then
  echo 'Relay systemd unit is missing. Use Install/Upgrade.'; exit 1
fi
sudo systemctl enable nativoagent-relay.service
sudo systemctl start nativoagent-relay.service
read -r -p 'Restart Relay to re-read its configuration? [y/N]: ' restart
if [[ ${restart,,} == y || ${restart,,} == yes ]]; then sudo systemctl restart nativoagent-relay.service; fi
sudo systemctl --no-pager --full status nativoagent-relay.service || true
if command -v curl >/dev/null; then curl --max-time 4 -fsS 'http://127.0.0.1:6060/api/health' || true; echo; fi
if [[ -f "$HOME/.config/systemd/user/nativoagent-worker.service" ]]; then
  systemctl --user daemon-reload
  systemctl --user --no-pager status nativoagent-worker.service || true
fi
echo 'Repair check complete; no private files were deleted.'
