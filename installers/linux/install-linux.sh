#!/usr/bin/env bash
# NativoAgent.NET guided Linux installer. Run from the extracted official archive.
set -Eeuo pipefail
umask 077

say() { printf '\n== %s ==\n' "$*"; }
ask() { local q="$1" default="${2-}" answer; read -r -p "$q${default:+ [$default]}: " answer; printf '%s' "${answer:-$default}"; }
yes() { local q="$1" default="${2:-y}" answer; read -r -p "$q [${default^^}/$( [[ $default == y ]] && echo n || echo y )]: " answer; answer="${answer:-$default}"; [[ ${answer,,} == y || ${answer,,} == yes ]]; }
secret() { local s; read -rs -p "$1: " s; printf '\n' >&2; printf '%s' "$s"; }
random_token() { head -c 48 /dev/urandom | base64 | tr '+/' '-_' | tr -d '=\n'; }
value_from_file() { local key="$1" file="$2"; [[ -f "$file" ]] && grep -m1 "^${key}=" "$file" | cut -d= -f2- || true; }
fail() { printf 'Setup stopped: %s\n' "$*" >&2; exit 1; }

[[ $(id -u) != 0 ]] || fail 'Run this installer as your normal desktop user; it will request sudo only when needed.'
command -v sudo >/dev/null || fail 'sudo is required to register a system service.'
for executable in curl tar grep base64 git; do command -v "$executable" >/dev/null || fail "$executable is required. Install it with your Linux package manager."; done
source_dir=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
[[ -f "$source_dir/src/NativoRelay.Server/NativoRelay.Server.csproj" ]] || fail 'The source tree was not found beside the installer.'
username=$(id -un)
group=$(id -gn)
user_home="$HOME"
config_dir=/etc/nativoagent
config="$config_dir/service.env"
chat_dir="$user_home/.local/share/nativoagent/chat"
upload_dir="$user_home/.local/share/nativoagent/uploads"
auth_dir="$user_home/.local/share/NativoAgent"
models_dir="$user_home/.local/share/nativoagent/models"
workspace_default="$user_home/NativoAgentWorkspace"

say 'NativoAgent.NET Linux Setup Wizard - 1.0 Installer Preview'
echo 'This wizard builds the server and CLI, then enables a systemd service under your account.'
echo 'The relay binds to localhost. Phone access uses private Tailscale HTTPS.'
yes 'Continue?' y || exit 0
sudo -v
mkdir -p "$chat_dir" "$upload_dir" "$auth_dir" "$models_dir"
chmod 700 "$chat_dir" "$upload_dir" "$auth_dir" "$models_dir"
old_workspace=$(sudo sh -c "grep '^NATIVO_WORKSPACE=' '$config' | head -n1 | cut -d= -f2-" 2>/dev/null || true)
workspace=$(ask 'Workspace directory' "${old_workspace:-$workspace_default}")
mkdir -p "$workspace"

say 'Choose your chat provider'
echo '[1] OpenAI-compatible API'
echo '[2] Ghost / local AI (llama.cpp or an existing endpoint)'
echo '[3] ChatGPT browser sign-in (OAuth)'
mode=$(ask 'Select 1, 2 or 3' 1)
provider=''; api_url=''; api_key=''; api_model=''; ghost_url=''; ghost_exe=''; ghost_model=''; ghost_layers='0'
reasoning=auto
if [[ $mode == 1 ]]; then
  provider=api
  api_url=$(ask 'Chat completions URL' 'https://api.openai.com/v1/chat/completions')
  if [[ ! $api_url =~ ^https:// && ! $api_url =~ ^http://(127\.0\.0\.1|localhost)(:|/) ]]; then fail 'Provider URL must be HTTPS or local loopback HTTP.'; fi
  api_model=$(ask 'Model ID' 'gpt-4.1-mini')
  api_key=$(secret 'API key (hidden; stored in root-only config)')
  reasoning=$(ask 'Reasoning effort (auto recommended)' auto)
  [[ $reasoning =~ ^(auto|none|minimal|low|medium|high|xhigh|max)$ ]] || fail 'Invalid reasoning effort.' 
elif [[ $mode == 2 ]]; then
  provider=ghost
  echo '[1] Connect to existing local OpenAI-compatible server'
  echo '[2] Launch and supervise a local GGUF model'
  ghost_mode=$(ask 'Select 1 or 2' 1)
  if [[ $ghost_mode == 1 ]]; then
    ghost_url=$(ask 'Ghost chat completions URL' 'http://127.0.0.1:8181/v1/chat/completions')
    [[ $ghost_url =~ ^http://(127\.0\.0\.1|localhost)(:|/) ]] || fail 'Ghost URL must be on the local loopback interface.'
  elif [[ $ghost_mode == 2 ]]; then
    ghost_model=$(ask 'GGUF model file (blank = download official Qwen 1.5B Q4_K_M, ~1.1 GB)' '')
    if [[ -z $ghost_model ]]; then
      yes 'Download the Qwen GGUF model from Hugging Face now?' y || fail 'Choose a GGUF model first.'
      ghost_model="$models_dir/qwen2.5-1.5b-instruct-q4_k_m.gguf"
      if [[ ! -f $ghost_model ]]; then
        curl -fL --retry 3 -o "$ghost_model.partial" \
          'https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/qwen2.5-1.5b-instruct-q4_k_m.gguf' || fail 'The model download failed.'
        mv "$ghost_model.partial" "$ghost_model"
      fi
    fi
    [[ -f $ghost_model && $ghost_model == *.gguf ]] || fail 'The GGUF file was not found.'
    if command -v nvidia-smi >/dev/null && nvidia-smi -L; then
      ghost_layers=$(ask 'NVIDIA GPU layers (0=CPU, 20=conservative)' 20)
      [[ $ghost_layers =~ ^[0-9]+$ ]] && (( ghost_layers <= 99 )) || fail 'GPU layers must be 0-99.'
    else
      echo 'NVIDIA tools were not detected; CPU inference will be used.'
      ghost_layers=0
    fi
    ghost_exe=$(command -v llama-server || true)
    ghost_exe=$(ask 'Full path to llama-server binary (blank = build from official source)' "$ghost_exe")
    if [[ -z $ghost_exe ]]; then
      yes 'Build llama.cpp from the official ggml-org GitHub source? This may require CUDA Toolkit and CMake.' y || fail 'llama-server is required.'
      if ! command -v cmake >/dev/null || ! command -v c++ >/dev/null; then
        if command -v apt-get >/dev/null; then
          say 'Installing C++ build dependencies with apt'
          sudo apt-get update
          sudo apt-get install -y cmake build-essential git
        else
          fail 'Install CMake and a C++ compiler using your distribution package manager, then rerun Setup.'
        fi
      fi
      git_dir="$user_home/.local/share/nativoagent/llama.cpp"
      if [[ ! -d "$git_dir/.git" ]]; then git clone --depth 1 https://github.com/ggml-org/llama.cpp.git "$git_dir"; fi
      if [[ $ghost_layers -gt 0 && $(command -v nvcc || true) ]]; then
        cmake -S "$git_dir" -B "$git_dir/build" -DGGML_CUDA=ON -DCMAKE_BUILD_TYPE=Release
      else
        echo 'CUDA Toolkit not found or GPU layers disabled; building CPU backend.'
        ghost_layers=0
        cmake -S "$git_dir" -B "$git_dir/build" -DCMAKE_BUILD_TYPE=Release
      fi
      cmake --build "$git_dir/build" --config Release --target llama-server -j 2
      ghost_exe="$git_dir/build/bin/llama-server"
    fi
    [[ -x $ghost_exe ]] || fail 'The selected llama-server executable is not runnable.'
    ghost_port=$(ask 'Local Ghost port (1024-65535)' 8181)
    [[ $ghost_port =~ ^[0-9]+$ ]] && (( ghost_port >= 1024 && ghost_port <= 65535 )) || fail 'Invalid Ghost port.'
    ghost_url="http://127.0.0.1:$ghost_port/v1/chat/completions"
  else fail 'Invalid Ghost mode.' ; fi
elif [[ $mode == 3 ]]; then provider=oauth
else fail 'Invalid provider selection.'; fi

say 'Prepare .NET 10 and publish the programs'
if command -v dotnet >/dev/null && dotnet --list-sdks | grep -q '^10\.'; then
  dotnet_cmd=$(command -v dotnet)
else
  say 'Installing the official .NET 10 SDK for this Linux user'
  yes 'Download and install .NET SDK 10 to ~/.dotnet?' y || fail '.NET 10 SDK is required to build this source package.'
  tmpinstall=$(mktemp)
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$tmpinstall"
  bash "$tmpinstall" --channel 10.0 --install-dir "$user_home/.dotnet"
  rm -f "$tmpinstall"
  dotnet_cmd="$user_home/.dotnet/dotnet"
fi
[[ -x "$dotnet_cmd" ]] || fail 'dotnet executable not found after SDK installation.'
case "$(uname -m)" in x86_64) rid=linux-x64;; aarch64) rid=linux-arm64;; *) fail 'Only Linux x64 and arm64 are supported by this preview.';; esac
release_dir="/opt/nativoagent/releases/$(date +%Y%m%d-%H%M%S)"
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
"$dotnet_cmd" publish "$source_dir/src/NativoRelay.Server/NativoRelay.Server.csproj" -c Release -r "$rid" --self-contained true -o "$stage/server"
"$dotnet_cmd" publish "$source_dir/src/NativoAgent/NativoAgent.csproj" -c Release -r "$rid" --self-contained true -o "$stage/cli"
"$dotnet_cmd" publish "$source_dir/src/NativoRelay.Worker/NativoRelay.Worker.csproj" -c Release -r "$rid" --self-contained true -o "$stage/worker"
if [[ $provider == oauth ]]; then
  say 'Sign in with ChatGPT using your browser'
  NATIVO_AUTH_DIR="$auth_dir" "$stage/cli/nativoagent" auth login || fail 'OAuth login failed.'
fi
old_phone=$(sudo sh -c "grep '^NATIVO_RELAY_PHONE_TOKEN=' '$config' | head -n1 | cut -d= -f2-" 2>/dev/null || true)
old_worker=$(sudo sh -c "grep '^NATIVO_RELAY_WORKER_TOKEN=' '$config' | head -n1 | cut -d= -f2-" 2>/dev/null || true)
phone_token="${old_phone:-$(random_token)}"
worker_token="${old_worker:-$(random_token)}"
sudo install -d -m 755 "$release_dir"
sudo cp -a "$stage/server" "$stage/cli" "$stage/worker" "$release_dir/"
sudo chmod -R a+rX "$release_dir"
sudo chmod +x "$release_dir/server/NativoRelay.Server" "$release_dir/cli/nativoagent" "$release_dir/worker/NativoRelay.Worker"
sudo ln -sfn "$release_dir/cli/nativoagent" /usr/local/bin/nativoagent

# A root-only systemd EnvironmentFile is the secure carrier for service settings.
sudo install -d -m 700 "$config_dir"
secret_temp=$(mktemp)
chmod 600 "$secret_temp"
{
  printf 'NATIVO_RELAY_PHONE_TOKEN=%s\nNATIVO_RELAY_WORKER_TOKEN=%s\n' "$phone_token" "$worker_token"
  printf 'NATIVO_WORKSPACE=%s\nNATIVO_RELAY_BIND=http://127.0.0.1:6060\n' "$workspace"
  printf 'NATIVO_CHAT_DIR=%s\nNATIVO_RELAY_UPLOAD_DIR=%s\nNATIVO_AUTH_DIR=%s\n' "$chat_dir" "$upload_dir" "$auth_dir"
  printf 'NATIVO_CHAT_PROVIDER=%s\nNATIVO_REASONING_EFFORT=%s\n' "$provider" "$reasoning"
  [[ $provider == api ]] && printf 'NATIVO_RELAY_API_URL=%s\nNATIVO_RELAY_MODEL=%s\nNATIVO_RELAY_API_KEY=%s\n' "$api_url" "$api_model" "$api_key"
  [[ $provider == ghost ]] && printf 'NATIVO_GHOST_URL=%s\nNATIVO_GHOST_PROMPT_BUDGET_TOKENS=1300\nNATIVO_GHOST_MAX_OUTPUT_TOKENS=160\n' "$ghost_url"
  if [[ $provider == ghost && -n $ghost_exe ]]; then
    printf 'NATIVO_GHOST_EXE=%s\nNATIVO_GHOST_MODEL_FILE=%s\nNATIVO_GHOST_PORT=%s\n' "$ghost_exe" "$ghost_model" "$ghost_port"
    printf 'NATIVO_GHOST_GPU_LAYERS=%s\nNATIVO_GHOST_CONTEXT=2048\n' "$ghost_layers"
  fi
} > "$secret_temp"
sudo install -m 600 "$secret_temp" "$config"
rm -f "$secret_temp"

unit_temp=$(mktemp)
cat > "$unit_temp" <<UNIT
[Unit]
Description=NativoAgent.NET private relay and optional Ghost backend
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
User=$username
Group=$group
Environment=HOME=$user_home
EnvironmentFile=$config
WorkingDirectory=$release_dir/server
ExecStart=$release_dir/server/NativoRelay.Server
Restart=on-failure
RestartSec=5
TimeoutStopSec=20
NoNewPrivileges=true
PrivateTmp=true

[Install]
WantedBy=multi-user.target
UNIT
sudo install -m 644 "$unit_temp" /etc/systemd/system/nativoagent-relay.service
rm -f "$unit_temp"
sudo systemctl daemon-reload
sudo systemctl enable nativoagent-relay.service
sudo systemctl restart nativoagent-relay.service
say 'Checking local service'
ready=no
for i in $(seq 1 25); do
  if curl -fsS --max-time 2 http://127.0.0.1:6060/api/health >/dev/null 2>&1; then ready=yes; break; fi
  sleep 1
done
if [[ $ready != yes ]]; then echo 'Service health check failed. View logs using your system journal viewer.'; fi

# Create a clickable local chat launcher for desktops with xdg-open.
if command -v xdg-open >/dev/null; then
  mkdir -p "$user_home/.local/share/applications"
  cat > "$user_home/.local/share/applications/nativoagent-chat.desktop" <<'LAUNCHER'
[Desktop Entry]
Type=Application
Name=NativoAgent Chat
Comment=Open the local NativoAgent Relay chat
Exec=xdg-open http://127.0.0.1:6060/
Icon=utilities-terminal
Terminal=false
Categories=Network;Utility;
LAUNCHER
  chmod 644 "$user_home/.local/share/applications/nativoagent-chat.desktop"
fi
say 'Optional mobile connection over Tailscale' 
if yes 'Configure private Tailscale HTTPS now?' y; then
  if ! command -v tailscale >/dev/null; then
    if yes 'Install official Tailscale Linux package using its installer?' n; then
      tailscale_install=$(mktemp)
      curl -fsSL https://tailscale.com/install.sh -o "$tailscale_install"
      sudo sh "$tailscale_install"
      rm -f "$tailscale_install"
    fi
  fi
  if command -v tailscale >/dev/null; then
    echo 'Tailscale must be signed in before Serve can start. No public Funnel is enabled.'
    if yes 'Assign Tailscale HTTPS port 8444 to this relay? Existing settings on that port may change.' y; then
      sudo tailscale serve --bg --https=8444 http://127.0.0.1:6060 || echo 'Please sign in to Tailscale and enable HTTPS, then retry.'
      sudo tailscale serve status || true
    fi
  else echo 'Tailscale is missing; you can install it later.'; fi
fi
say 'Optional Worker setup'
if yes 'Configure a background Worker for this Linux user? (no interactive approvals in systemd)' n; then
  bash "$source_dir/installers/linux/setup-worker.sh"
fi
say 'Optional Android APK builder'
if yes 'Build/install the Android APK on this Linux host?' n; then
  bash "$source_dir/installers/linux/build-android.sh"
fi
say 'Setup finished'
printf 'Provider: %s\nLocal health: http://127.0.0.1:6060/api/health\n' "$provider"
printf 'Keep this mobile phone token private: %s\n' "$phone_token"
printf 'Your configuration: %s (root-only)\n' "$config"
echo 'In the Android app, enter the HTTPS address displayed by Tailscale Serve and the phone token.'
