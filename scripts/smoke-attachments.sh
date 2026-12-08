#!/usr/bin/env bash
set -euo pipefail
: "${NATIVO_RELAY_PHONE_TOKEN:?Export NATIVO_RELAY_PHONE_TOKEN before testing.}"
BASE="${NATIVO_RELAY_SMOKE_URL:-http://127.0.0.1:6060}"
TMP="$(mktemp)"
trap 'rm -f "$TMP"' EXIT
printf 'Test attachment for NativoRelay\n' > "$TMP"
# Explicit name conveys a supported extension; temp file has none.
REPLY="$(curl --fail-with-body -sS -H "Authorization: Bearer ${NATIVO_RELAY_PHONE_TOKEN}" -F "file=@${TMP};filename=test-agent.txt" "${BASE}/api/attachments")"
ID="$(python3 -c 'import json,sys; print(json.loads(sys.stdin.read())["id"])' <<< "$REPLY")"
[ "${#ID}" -eq 32 ]
curl --fail-with-body -sS -H "Authorization: Bearer ${NATIVO_RELAY_PHONE_TOKEN}" "${BASE}/api/attachments/${ID}" >/dev/null
curl --fail-with-body -sS -X DELETE -H "Authorization: Bearer ${NATIVO_RELAY_PHONE_TOKEN}" "${BASE}/api/attachments/${ID}" >/dev/null
printf 'OK: upload, authenticated read and test file deletion passed.\n'
