# v1.3.5 — Native Agent (preview)

### Relay startup and workspace privacy

Heartbeat and Dreaming are scheduled by default. The first run occurs after each full interval of Relay uptime. Check the authenticated GET /api/chat/status response under routines. Set either variable to off in service.env before starting the Relay to disable it.

- NATIVO_RELAY_HEARTBEAT (30 minutes): counts open HEARTBEAT.md items (up to 20); never executes them or logs their content.
- NATIVO_RELAY_DREAMING (24 hours): **sends MEMORY.md excerpts and recent daily notes to the configured chat provider**, which may be remote and billable. Set NATIVO_RELAY_DREAMING=off if this is not appropriate. With daily notes present, it requests a tool-free reflection and appends it to DREAMS.md for review, without editing MEMORY.md. Unchanged inputs are skipped within the same process.
- GhostJI: for http://127.0.0.1:18792/v1/chat/completions only, the CLI and Relay load a raw Bearer key from NATIVO_GHOST_KEY_FILE (Windows default if present: D:\GhostJI\engine.key). Keep the file private and readable by the service account. Other API endpoints retain their existing credentials. Never use the phone token as a model key.

A volta ao fluxo simples: a IA usa o shell real da máquina Worker (PowerShell/Bash) e navegador, com as permissões do usuário conectado. Não há ferramentas workspace.list/read/write/build expostas no chat, nem bloqueio por pasta, extensão, lote ou repetição. A pasta configurada serve somente como diretório inicial.

- Uma única conversa de ferramentas, sem reconstruir prompts a cada oito ações. A IA decide quando responder.
- Execução no Relay em segundo plano, inclusive para /agent nos endpoints antigos; não depende do celular conectado.
- Erros confirmados de comandos voltam à IA; falhas temporárias do provedor são reconectadas sem reaplicar comandos. Resultado incerto é comunicado à IA para verificar o estado real.
- O shell precisa estar autorizado no Worker; mantém autenticação e o botão Stop. O Worker não é sandbox.

## Atualização
**Windows:** aguarde o fim da operação atual, execute Update-ChatAgent.cmd como administrador, execute Enable-NativeWorker.cmd uma vez como o usuário que roda o Worker (confirme YES), feche a janela antiga do Worker e abra o atalho novamente. O APK existente permanece compatível.

**Linux:** bash installers/linux/upgrade-chat-agent.sh; no host Worker, bash installers/linux/enable-native-worker.sh (confirme YES). Reinicie quaisquer Workers manuais.

No chat, use Agent Mode. O Worker deve estar online e o Relay deve permanecer ligado; o celular pode sair do app. Comandos comuns têm até 10 minutos; processos persistentes devem ser iniciados por mecanismos apropriados. Autorize o shell somente em uma conexão privada e autenticada.
# v1.3.4 — Chat Agent Recovery (preview)

Atualização da 1.3.3: o contexto interno pode exceder 6.000 caracteres sem interromper a execução. Arquivos textuais como Kconfig, linker.ld, board.dts e arquivos de extensão própria podem ser editados/lidos. Erros de ferramentas retornam como feedback ao modelo; a fila não acumula indefinidamente os resultados já consumidos. Sem Missions, Resume ou bloqueio por repetição.

**Windows:** depois de deixar finalizar as operações em andamento, execute `Update-ChatAgent.cmd` como administrador. O atualizador publica Relay e Worker e preserva configuração/conversas. Feche a janela antiga do Worker e reabra seu atalho. O APK da v1.3.3 não precisa mudar.

**Linux:** `bash installers/linux/upgrade-chat-agent.sh` na máquina do Relay. Se o Worker roda em outro host, atualize-o nesse host também. 

Permissões existentes do Worker e autenticação são preservadas; o editor continua sendo textual. Se uma operação em andamento for interrompida por timeout, confira o estado antes de repetir.
> **v1.3.3 preview:** The former *Continuous Missions* subsystem has been removed.
> Use **Agent Mode** directly in the Android chat. The Relay executes repeated tool
> batches in the background, without Resume, blocked, or automatic repetition bans.
> Read [docs/CHAT_AGENT_V133.md](docs/CHAT_AGENT_V133.md) before upgrading.

**v1.3.1 loop-fix preview:** See [mission continuity and safe updater](docs/MISSION_LOOPFIX_V131.md).

> **v1.2 Agent Execution preview:** ChatGPT OAuth and compatible API models can now perform scoped development tasks using `/agent ...` through an explicitly configured, connected Worker. The default chat remains text-only, and Ghost GGUF local chat is not yet a tool-using agent. See [Agent Execution v1.2](docs/AGENT_EXECUTION_V12.md). Source preview only; compile/test before enabling edits on important repositories.

# NativoAgent.NET

**A local-first AI agent for Windows and Linux, written in C# / .NET 10.**

[![Build](https://img.shields.io/badge/CI-GitHub%20Actions-blue)](.github/workflows/build.yml) [![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE) [![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)

> **Integrated installer preview (v1.0) / source release.** Installer scripts and the API/Ghost mobile bridge have not yet completed live end-to-end testing or an independent security audit. Use only on systems you control.

NativoAgent.NET brings together an interactive and non-interactive CLI, AI-assisted local automation, Playwright browsing, Markdown-based memory, skills, a text-only multi-agent team, a private relay, and native Android/Windows clients.


## Ghost Smart Context (v1.1 preview)

Local Ghost/llama.cpp chat now uses a **bounded outgoing prompt** rather than blindly
appending 16 previous turns and multiple large workspace Markdown files. The complete
conversation remains saved in its existing JSON session; only the outgoing request is
shortened. Older user topics are recalled using a short **extractive recap**, not an
AI-generated semantic summary. No private conversation is sent to a third-party summarizer.

For Ghost, streaming tokens are relayed to the smartphone as they arrive, and the relay
provides status/keepalive events while the local model processes a prompt. The non-Ghost
providers and their reasoning options remain unchanged. See
[Ghost Smart Context Guide](docs/GHOST_SMART_CONTEXT.md) for limits, upgrades, mobile
compatibility, diagnostics and rollback.

## What it does

- **CLI:** `nativoagent repl`, `nativoagent chat "..."`, `nativoagent auth login`, `--provider`, `--model`, `--reasoning`.
- **Three chat connections:** an OpenAI-compatible API, eligible ChatGPT sign-in through OAuth, or a local Ghost/llama.cpp-compatible server. Provider availability and entitlement vary.
- **Reasoning configuration:** `auto` (safe default: omit the optional parameter), `none`, `minimal`, `low`, `medium`, `high`, `xhigh`, `max`. Chat Completions uses `reasoning_effort`; Responses uses `reasoning.effort`. The API-key path retries once without an explicitly rejected parameter.
- **Local automation:** PowerShell on Windows / Bash on Linux. **No sandbox.** Local command approval is enabled by default.
- **Browser:** managed Chromium via Playwright.
- **Markdown workspace:** `AGENTS.md`, `IDENTITY.md`, `SOUL.md`, `MEMORY.md`, dated notes, heartbeat and optional memory reflections.
- **Skills and team:** OpenClaw-style `SKILL.md` inventory and a sequential `researcher → writer → reviewer` pipeline. This is **not** native OpenClaw subprocess support.
- **Private relay:** server, outbound worker, heartbeat/job supervision, screenshots and remote actions; private HTTPS/VPN is mandatory.
- **Native client:** .NET MAUI Android / Windows source code, a selectable/copyable chat and remote worker controls.

## Guided installation (v1.0 preview) — no commands to type

The guided host installer is intended for users who want NativoAgent running as a **Windows service** or **Linux systemd service**. It builds from this source package, asks for a workspace and chat provider, creates private authentication tokens, and optionally configures private Tailscale HTTPS for the Android app. The Control Center also offers Worker installation, APK building, guided USB pairing, repair, uninstallation and status checks.

- **Windows:** Extract the archive, then **double-click `Install-Windows.cmd`**, choose **Install / upgrade** in the Control Center, and approve the administrator prompt. Follow the setup wizard. Requires internet for SDK/package downloads.
- **Linux (systemd):** Extract the archive, mark `Install-Linux.sh` executable if your file manager requires it, then select **Run as Program / Run in Terminal**. Choose **Install / upgrade** in Control Center; it prompts for `sudo` as needed. Supported preview targets: Linux x64/arm64 with systemd.
- **Chat providers:** ChatGPT sign-in (OAuth), an OpenAI-compatible API, or **Ghost** through an existing local OpenAI-compatible server or a locally managed `llama.cpp` **GGUF** model.
- **Ghost / NVIDIA:** The installer can download a compatible Windows CUDA backend and an optional small GGUF model. Linux can build `llama.cpp` from source and use CUDA if the toolkit and driver are installed. It does **not** train a model, install proprietary drivers without consent, or automatically install a custom Ghost codebase that was not supplied.
- **Worker:** Optional local Worker is published by host setup. Windows uses a user-logon scheduled task with a visible console for local approvals; Linux offers a user-level systemd worker for non-interactive jobs plus a separate terminal launcher for interactive approvals. Remote shell remains disabled by default.
- **Mobile:** Control Center can install MAUI/Android prerequisites after consent, compile a fully embedded debug-signed APK, install it by authorized USB/ADB, and offer private server settings to the phone with an on-device confirmation. Manual APK installation remains available. Phone chat uses the **server-selected provider** (API, OAuth or local Ghost).

**Safety:** Remote shell is *not* enabled automatically. Windows service credentials are stored in an ACL-restricted file under `C:\ProgramData\NativoAgent`; Linux credentials in root-only `/etc/nativoagent/service.env`. The Relay binds to `127.0.0.1` and Tailscale **Serve** is optional. **Tailscale Funnel is never enabled.** Admin rights, authentication, downloads and model/license choices require explicit user interaction. Do not publish those config files or QR/phone tokens.

> **Preview limitation:** These setup scripts and the new relay provider bridge have undergone offline checks, but have not been executed end-to-end as Windows/Linux installations or validated with your Ghost model. Backup existing workspaces before using this preview on a computer that hosts important projects. See [installer guide](docs/INSTALLER_WIZARD.md) for prerequisites, troubleshooting and rollback.

## Quick start

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and then:

```bash
dotnet build src/NativoAgent/NativoAgent.csproj -c Release
dotnet run --project src/NativoAgent/NativoAgent.csproj -- --help
dotnet run --project src/NativoAgent/NativoAgent.csproj -- repl
```

PowerShell, OpenAI-compatible API:

```powershell
$env:NATIVO_API_KEY = '<your-api-key>'
$env:NATIVO_MODEL = '<your-model-id>'
dotnet run --project src/NativoAgent/NativoAgent.csproj -- chat 'Explain what this project does' --provider api --reasoning medium
```

Compatible local endpoint (for example, a local model server on loopback):

```powershell
$env:NATIVO_API_URL = 'http://127.0.0.1:8080/v1/chat/completions'
$env:NATIVO_MODEL = '<your-local-model>'
dotnet run --project src/NativoAgent/NativoAgent.csproj -- chat 'Hello' --provider api --reasoning auto
```

Eligible ChatGPT OAuth:

```bash
dotnet run --project src/NativoAgent/NativoAgent.csproj -- auth login
dotnet run --project src/NativoAgent/NativoAgent.csproj -- chat 'Review this design' --provider chatgpt
```

To publish an executable, run `dotnet publish src/NativoAgent/NativoAgent.csproj -c Release -o ./publish`. On Windows the output contains `nativoagent.exe`; on Linux it contains `nativoagent`.

For headless Linux use `auth headless` with a trusted SSH tunnel (see [CLI guide](docs/CLI.md)). Your ChatGPT subscription is **not** an API key and does **not** necessarily grant API billing or OAuth access.

## Architecture

```text
User → CLI / native app → Agent (API or OAuth)
                        ├── Markdown workspace / skills / team
                        ├── Local shell & Playwright browser
                        └── Private relay server (loopback)
                                  ↑ outbound HTTPS polling
                             Remote worker → GPU / apps / VM
```

The relay chat endpoint is **text-only and exposes no AI shell tools**. Remote tasks require separate authorization. A long-lived server or VM should be started through `process.start`, not a foreground `shell.run` task. See [architecture](docs/ARCHITECTURE.md), [relay guide](docs/RELAY.md), and [security](SECURITY.md).

## Build and tests

```bash
dotnet build NativoAgent.NET.slnx -c Release
dotnet run --project tests/NativoAgent.WorkspaceTests/NativoAgent.WorkspaceTests.csproj
dotnet run --project tests/NativoAgent.ChatTests/NativoAgent.ChatTests.csproj
dotnet run --project tests/NativoAgent.CliTests/NativoAgent.CliTests.csproj
```

Windows/Android GUI requires the MAUI workload and Android SDK:

```powershell
dotnet build apps/NativoAgent.Mobile/NativoAgent.Mobile.csproj -f net10.0-windows10.0.19041.0 -c Debug
dotnet build apps/NativoAgent.Mobile/NativoAgent.Mobile.csproj -f net10.0-android -c Debug
```

The mobile app's new `ApplicationId` is intentionally distinct from earlier personal builds, so it installs separately. Existing secure credentials and private workspace files are **not** migrated into this public source release.

## Documentation

[GitHub publication](docs/GITHUB_PUBLISH.md) · [CLI](docs/CLI.md) · [API reasoning](docs/API_REASONING.md) · [Relay](docs/RELAY.md) · [Architecture](docs/ARCHITECTURE.md) · [Deployment](docs/DEPLOYMENT.md) · [OpenClaw file compatibility](docs/OPENCLAW_COMPATIBILITY.md) · [Contributing](CONTRIBUTING.md)

## Contributing

Issues, focused pull requests, tests, documentation improvements, and security reviews are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) and [SECURITY.md](SECURITY.md) before submitting code. **Never include workspaces, tokens, screenshots containing private data, or connection details in issues or commits.**

## License and creator

MIT license; see [LICENSE](LICENSE). Created as an independent community-oriented .NET agent project. More work by the creator: [Luiz Bella Artes](https://luiz-bella-artes.net/).

NativoAgent.NET is an independent project and is not endorsed by OpenAI, Microsoft, or OpenClaw.


## Continuous missions + local Ghost agent tools (v1.3 preview)

A new opt-in supervisor supports persistent multi-cycle missions with SQLite checkpoints, pause/resume/cancel controls in the Android app, and scoped Worker tools for Ghost (`llama.cpp --jinja`), OAuth and compatible APIs. See [the v1.3 guide](docs/CONTINUOUS_MISSIONS_V13.md). This is a preview: verify with an isolated, read-only project first, and keep credentials out of the repository.


