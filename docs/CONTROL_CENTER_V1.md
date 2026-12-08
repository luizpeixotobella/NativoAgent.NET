# NativoAgent.NET v1.0 Installer Preview — Control Center

This is an **auditable, unsigned source-based preview**, not a signed MSI, MSIX, DEB or Play Store APK. The desktop installers ask questions; end users do not need to type code or write scripts. They **do** need to authorize OS security prompts, choose AI settings, sign in where required, and grant Android USB-debugging permission if they select USB setup. Internet access and downloading large binaries may be required.

## Windows: one launcher, six options

Extract the ZIP to a normal folder. Double-click **`Install-Windows.cmd`**. Choose:

1. **Install / Upgrade**: select workspace, API/OAuth/Ghost, optionally obtain .NET 10, publish the CLI, Relay Server and Worker, register `NativoAgentRelay` as an automatic Windows service, configure private Tailscale Serve if desired, configure desktop Worker and optionally run the Android APK wizard.
2. **Worker Setup**: copies a private worker token to `%LOCALAPPDATA%\NativoAgent\worker.env`, creates a desktop launcher and (optionally) a Task Scheduler entry at the **interactive user's sign-in**. Local approvals require an open console. Shell is disabled unless expressly selected. Browser automation requires optional Chromium setup. **Close older manually launched workers for the same device ID.**
3. **Build Android APK**: checks .NET 10, MAUI Android, JDK 21 and Android SDK; offers downloads where supported; builds a **fully embedded, debug-signed APK** (Fast Deployment off), copies it to `Downloads\NativoAgent-Mobile-Debug.apk`, optionally installs over authorized USB/ADB and offers pairing settings to the app. The app asks whether to accept the configuration before using it. No tokens are sent to a web QR-generation service.
4. **Repair**: verifies automatic service startup, restart policy, health endpoint and published Worker. Does not overwrite settings, model files, or conversation data.
5. **Uninstall**: after explicit confirmation removes the Relay service, Worker scheduled task, program binaries and launchers. **Private data is retained by default.** An additional `DELETE-DATA` confirmation wipes only managed NativoAgent private locations (not arbitrary custom workspaces).
6. **Status**: shows Windows service, Worker task and local health.

The installed Relay service executes as Windows LocalSystem. Worker runs in the **signed-in desktop user's session**, not as LocalSystem, to handle UI approvals and local apps. If UAC elevation changes to a different administrator account, the Worker would be configured for that administrator; run the Worker setup for the intended user account or deploy under an admin account you use interactively.

The Relay listens on `127.0.0.1:6060`; never expose it directly to the public internet. Use **Tailscale Serve**, not Funnel. The phone uses the HTTPS hostname returned by Tailscale and a **separate phone token**. You can change providers without reinstalling the phone; the mobile client routes text chats through the host Relay.

## Linux (systemd): guided console menus

Extract the project on a systemd Linux host and run `Install-Linux.sh` from a terminal or file manager's **Run in Terminal** feature. It opens the same six-choice menu.

Install/Upgrade publishes self-contained server, CLI **and Worker** binaries and registers `nativoagent-relay.service` under your Unix account; this requires `sudo`. Worker setup creates a root-token-derived, user-owned `~/.config/nativoagent/worker.env`, plus a **systemd user service** for non-interactive jobs. That service starts with the user's session and does *not* enable linger by default. Run `~/.local/bin/nativoagent-worker-interactive` from a terminal instead if tasks require interactive approval, after stopping the user service to avoid duplicate workers.

Linux APK Builder requires .NET 10 MAUI Android, Android SDK, and JDK 21. It offers installing JDK 21 via `apt` or `dnf` on supported distributions. Depending on the SDK location, additional administrative permissions may be necessary to install MAUI workloads. It creates a debug-signed test APK in `~/Downloads` and may install/pair using authorized ADB.

Uninstall disables both services, removes installed releases and launcher symlinks, and **preserves data by default**. It does not delete custom workspaces or turn off unrelated Tailscale settings. Repair checks the existing services and local health without deleting data.

## Ghost / NVIDIA

The host installer offers an existing local OpenAI-compatible endpoint, or a managed `llama-server` + GGUF model. GPU offloading needs a compatible backend and the NVIDIA driver/CUDA components for the actual hardware. If CUDA is unavailable or VRAM is insufficient, use CPU mode or fewer layers. The installer **does not** automatically convert, train, or replace a custom Ghost model/codebase. Custom Ghost can be integrated if it exposes a compatible local HTTP endpoint.

## Phone installation and pairing

- **With USB debugging**: authorize the connected phone, choose APK Builder → Install → Pair. The builder calls ADB with an explicit activity and private URL/token extras. The app displays the destination host and asks for approval; the token is saved in Android SecureStorage only upon acceptance. This pairing method requires a trusted computer and authorized debugging connection.
- **Without USB debugging**: transfer the generated debug APK to the phone manually; open it to install and type the private HTTPS URL and phone token. The installer can display/copy the phone token on the host.
- **After USB pairing**: disable USB debugging if you no longer need it, and disconnect the cable. The phone and host must both be logged into the same private Tailscale network.
- **APK distribution**: debug signing is for personal tests only. For public distribution, create your own release signing key and follow Android's release signing / Play Store procedures. Never commit signing keys.
- **QR pairing** is not included in this preview: handling bearer credentials by QR without a short-lived, one-use pairing flow would introduce avoidable leakage risks. Authorized USB pairing is the safer guided path included now.

## Troubleshooting and rollback

- **Server won't start**: check for an existing Relay process bound to port 6060; check Windows Event Viewer or `journalctl -u nativoagent-relay`. Setup preserves old release directories, but you should back up `%PROGRAMDATA%\NativoAgent` or `~/.local/share/nativoagent` and `/etc/nativoagent` before updating.
- **Phone launches splash and closes (Debug APK)**: use this builder's `EmbedAssembliesIntoApk=true` and `AndroidEnableFastDeployment=false`. If troubleshooting an old APK, use authorized ADB `logcat -b crash` to obtain the actual crash reason.
- **Phone can't chat**: confirm the Relay health endpoint on the host, Tailscale Serve HTTPS URL and phone token. Then check `/api/chat/status` (authenticated) and local model availability. An API-key chat is handled on the Relay, not directly in the phone.
- **Worker doesn't appear**: make sure the worker is running, has the *current* worker token and is using the loopback Relay URL. Windows Worker task only launches after user sign-in. A Linux user service cannot handle UI confirmation prompts.
- **Ghost model offline**: ensure `llama-server` is listening on the selected *loopback* port and the GGUF file exists. NVIDIA support varies with GPU architecture and installed CUDA runtime.
- **Repair without reinstalling**: choose Control Center → Repair. If Repair reports missing binaries, choose Install/Upgrade, preserve the same workspace and provider configuration, and avoid removing user data.
- **Rollback**: source install keeps prior release directories under `C:\Program Files\NativoAgent\releases` (Windows) or `/opt/nativoagent/releases` (Linux). A manual service-path rollback is possible, but there is not yet an automatic one-click rollback command.

## Security expectations

The agent can run native OS commands without a sandbox. **Do not run the Worker with unrestricted remote shell on machines containing sensitive data.** Persistent processes have an explicit allowlist and local approval. The installer does not silently activate public networking, enable arbitrary shell, install NVIDIA drivers or grant the Android app privileged OS access. Never publish `service.env`, `worker.env`, private workspaces, saved OAuth material, API keys, private GGUF models or debug signing keys. The source is suitable for review, not yet for unattended production deployment.
