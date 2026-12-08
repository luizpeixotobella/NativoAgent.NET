#!/usr/bin/env bash
set -Eeuo pipefail
printf 'NativoAgent Uninstaller - Linux\n'
echo 'This removes installed programs and service units; Tailscale and custom/external workspaces are untouched.'
read -r -p 'Type UNINSTALL to confirm: ' confirm
[[ $confirm == UNINSTALL ]] || { echo 'Cancelled.'; exit 0; }
if [[ -f "$HOME/.config/systemd/user/nativoagent-worker.service" ]]; then
  systemctl --user disable --now nativoagent-worker.service || true
  rm -f "$HOME/.config/systemd/user/nativoagent-worker.service"
  systemctl --user daemon-reload || true
fi
if sudo test -f /etc/systemd/system/nativoagent-relay.service; then
  sudo systemctl disable --now nativoagent-relay.service || true
  sudo rm -f /etc/systemd/system/nativoagent-relay.service
  sudo systemctl daemon-reload
fi
if [[ -L /usr/local/bin/nativoagent ]] && [[ $(readlink -f /usr/local/bin/nativoagent) == /opt/nativoagent/* ]]; then
  sudo rm /usr/local/bin/nativoagent
fi
sudo rm -rf /opt/nativoagent/releases
rmdir /opt/nativoagent 2>/dev/null || true
rm -f "$HOME/.local/bin/nativoagent-worker-interactive" "$HOME/.local/share/applications/nativoagent-chat.desktop"
echo 'Private data is preserved by default. This includes OAuth, tokens, models and chats.'
read -r -p 'Type DELETE-DATA to erase managed private data (Enter preserves it): ' purge
if [[ $purge == DELETE-DATA ]]; then
  sudo rm -rf /etc/nativoagent
  rm -rf "$HOME/.config/nativoagent" "$HOME/.local/share/nativoagent" "$HOME/.local/share/NativoAgent"
  echo 'Managed private data deleted; external workspaces left intact.'
else
  echo 'Preserved /etc/nativoagent and ~/.config/nativoagent and ~/.local/share/nativoagent'
fi
echo 'Check Tailscale Serve manually if you no longer need the old private HTTPS route.'
