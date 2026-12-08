#!/usr/bin/env bash
set -euo pipefail
: "${NATIVO_RELAY_PHONE_TOKEN:?source ~/.config/nativorelay/server.env first}"
base="${1:-http://127.0.0.1:6060}"
base="${base%/}"
case "$base" in
  http://127.0.0.1:*|https://*) ;;
  *) echo "Use HTTP localhost ou HTTPS privado." >&2; exit 1;;
esac
printf 'Health: '
curl -fsS "$base/api/health"; printf '\n'
printf 'Chat status (token hidden): '
curl -fsS -H "Authorization: Bearer $NATIVO_RELAY_PHONE_TOKEN" \
  "$base/api/chat/status"; printf '\n'
echo 'To test history, open the app and create a conversation. This script does not call the AI provider.'
