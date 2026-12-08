# Guided installation — Windows and Linux (v1.0 installer preview)

The installation wizard is now the **NativoAgent Control Center**, with guided options for installation, local desktop Worker, Android debug APK, repair, uninstall and health/status diagnostics. For complete step-by-step instructions, safety notes, and known limitations, see **[Control Center v1.0](CONTROL_CENTER_V1.md)**.

## Installation without writing code

**Windows:** extract the official package and double-click `Install-Windows.cmd`. Choose **1 — Install / Upgrade**, then answer prompts for workspace, authentication/API or Ghost, Tailscale, Worker and Android. The setup registers the local Relay Server as an automatic Windows service. Windows elevation (UAC) is required.

**Linux (systemd):** extract the official package and launch `Install-Linux.sh` in a terminal. Choose **1 — Install / Upgrade**. The setup requests sudo for system service registration, installs the host into `/opt/nativoagent/releases`, and configures `nativoagent-relay.service`.

The optional desktop Worker can be enabled from the installer or separately through menu option 2. The optional APK builder can run at the end of install or separately through menu option 3. **Repair** and **Uninstall** are menu options 4 and 5. Uninstall preserves private conversations, workspace and credentials unless the user explicitly requests their deletion.

The phone accesses the Relay over private HTTPS using a separate phone token. The user must authorize external installations, phone debugging and provider credentials; the app cannot circumvent OS security prompts. USB pairing with on-phone confirmation is available; public QR-based token pairing is not included in this preview.

## Validated versus pending

The package has source-level and script syntax checks. Windows, Linux and Android install/recovery flows require end-to-end testing on representative systems before public release. No MSI, DEB, Play Store build or signed end-user release has yet been produced. Backup data and existing installers before changing a working instance.
