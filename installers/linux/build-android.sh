#!/usr/bin/env bash
set -Eeuo pipefail
source_dir=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
project="$source_dir/apps/NativoAgent.Mobile/NativoAgent.Mobile.csproj"
ask(){ local a; read -r -p "$1: " a; printf '%s' "$a"; }
yes(){ local a; read -r -p "$1 [y/N]: " a; [[ ${a,,} == y || ${a,,} == yes ]]; }
echo 'NativoAgent Android APK Builder (Linux): DEBUG signed APK, not Play Store release.'
yes 'Build APK now?' || exit 0
dotnet_cmd=$(command -v dotnet || true)
[[ -n $dotnet_cmd ]] || dotnet_cmd="$HOME/.dotnet/dotnet"
[[ -x $dotnet_cmd ]] || { echo '.NET SDK missing. Install via full setup first.'; exit 1; }
"$dotnet_cmd" --list-sdks | grep -q '^10\.' || { echo '.NET 10 SDK required.'; exit 1; }
if ! "$dotnet_cmd" workload list | grep -q 'maui-android'; then
  yes 'Install MAUI Android workload?' || exit 1
  "$dotnet_cmd" workload install maui-android
fi
jdk="${JAVA_HOME:-}"
if [[ -z $jdk ]] && command -v javac >/dev/null; then jdk=$(dirname "$(dirname "$(readlink -f "$(command -v javac)")")"); fi
if [[ -z $jdk || ! -x $jdk/bin/javac ]]; then
  echo 'Java JDK 21 is required.'
  if command -v apt-get >/dev/null && yes 'Install OpenJDK 21 using apt?'; then
    sudo apt-get update
    sudo apt-get install -y openjdk-21-jdk
  elif command -v dnf >/dev/null && yes 'Install OpenJDK 21 using dnf?'; then
    sudo dnf install -y java-21-openjdk-devel
  else
    echo 'Install JDK 21 via your distribution, then rerun APK Builder.'; exit 1
  fi
  jdk=$(dirname "$(dirname "$(readlink -f "$(command -v javac)")")")
fi
if ! "$jdk/bin/javac" -version 2>&1 | grep -q '^javac 21\.'; then
  found=$(find /usr/lib/jvm -maxdepth 3 -path '*java-21*/bin/javac' -type f -print -quit 2>/dev/null || true)
  if [[ -n $found ]]; then jdk=$(dirname "$(dirname "$found")"); fi
fi
"$jdk/bin/javac" -version 2>&1 | grep -q '^javac 21\.' || { echo 'The selected JDK is not version 21.'; exit 1; }
sdk="${ANDROID_HOME:-$HOME/Android/Sdk}"
if [[ ! -x "$sdk/platform-tools/adb" ]]; then
  yes "Install Android SDK to $sdk? (large download)" || exit 1
  mkdir -p "$sdk"
  "$dotnet_cmd" build "$project" -t:InstallAndroidDependencies -f net10.0-android "-p:AndroidSdkDirectory=$sdk" "-p:JavaSdkDirectory=$jdk" -p:AcceptAndroidSdkLicenses=True
fi
"$dotnet_cmd" build "$project" -f net10.0-android -c Debug "-p:AndroidSdkDirectory=$sdk" "-p:JavaSdkDirectory=$jdk" -p:EmbedAssembliesIntoApk=true -p:AndroidEnableFastDeployment=false -p:AndroidPackageFormats=apk
apk=$(find "$source_dir/apps/NativoAgent.Mobile/bin/Debug/net10.0-android" -type f -name '*Signed.apk' | head -n1)
[[ -n $apk ]] || { echo 'No signed APK found. Inspect build output.'; exit 1; }
mkdir -p "$HOME/Downloads"
out="$HOME/Downloads/NativoAgent-Mobile-Debug.apk"
cp "$apk" "$out"
echo "APK ready: $out"
if [[ -x "$sdk/platform-tools/adb" ]] && yes 'Install on a USB-authorized phone with ADB?'; then
  count=$("$sdk/platform-tools/adb" devices | awk '$2 == "device" {n++} END {print n+0}')
  if (( count != 1 )); then echo 'Connect exactly one authorized phone. Install APK manually instead.'; exit 0; fi
  "$sdk/platform-tools/adb" install -r "$out" || { echo 'Install failed; preserve existing phone data.'; exit 1; }
  echo 'Android app installed.'
  if yes 'Send private pairing settings to Android via authorized ADB?'; then
    token=$(sudo sed -n 's/^NATIVO_RELAY_PHONE_TOKEN=//p' /etc/nativoagent/service.env | head -n1)
    if (( ${#token} < 32 )); then echo 'Phone token missing; pair manually.'; exit 0; fi
    if command -v tailscale >/dev/null; then tailscale serve status || true; fi
    url=$(ask 'Private HTTPS Tailscale Relay URL (leave blank to skip)')
    [[ -n $url ]] || exit 0
    [[ $url == https://* ]] || { echo 'Only HTTPS URLs allowed for pairing.'; exit 1; }
    "$sdk/platform-tools/adb" shell am start -n 'net.nativoagent.mobile/.MainActivity' --es nativo_pair_url "$url" --es nativo_pair_token "$token"
    echo 'Confirm pairing in the Android app.'
  fi
fi
