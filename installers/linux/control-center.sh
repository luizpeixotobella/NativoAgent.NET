#!/usr/bin/env bash
set -Eeuo pipefail
base=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
while true; do
  printf '\n===== NATIVOAGENT.NET CONTROL CENTER (LINUX) =====\n'
  echo '[1] Install / upgrade Relay + CLI + Worker binaries'
  echo '[2] Configure Worker user service'
  echo '[3] Build / install / pair Android APK'
  echo '[4] Repair installation'
  echo '[5] Uninstall'
  echo '[6] Show service status'
  echo '[7] Configure scoped Agent Mode'
  echo '[8] Upgrade Relay + Worker to Agent Execution v1.2'
  echo '[0] Exit'
  read -r -p 'Choose: ' choice
  case "$choice" in
    1) bash "$base/install-linux.sh";;
    2) bash "$base/setup-worker.sh";;
    3) bash "$base/build-android.sh";;
    4) bash "$base/repair-linux.sh";;
    5) bash "$base/uninstall-linux.sh";;
    6) sudo systemctl --no-pager status nativoagent-relay.service || true; systemctl --user --no-pager status nativoagent-worker.service || true;;
    7) bash "$base/setup-agent-mode.sh";;
    8) bash "$base/upgrade-agent-execution.sh";;
    0) exit 0;;
    *) echo 'Unknown selection';;
  esac
  read -r -p 'Press Enter to return to menu...' _
done
