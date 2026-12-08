## v1.3.5 — Native Agent
- Direct native shell and browser tools replace workspace-only operations in agent mode.
- Continuous model/tool history, natural completion, no artificial tool-call batching.
- Legacy /agent requests start independent background runs, preserving the phone-disconnect behavior.
- Native shell has a ten-minute execution limit and the Worker uses its configured permissions; one-time opt-in script provided.
- Regression exercises 21 calls, a confirmed failure and natural model completion.
## v1.3.4 — Chat Agent recovery

- Internal continuation prompts no longer hit the user-input 6,000-character limit.
- Text read/write accepts project-specific filenames and nonstandard extensions, with content-based binary detection.
- Recoverable tool exceptions become model feedback instead of aborting the chat.
- Consumed chat-owned jobs no longer clog the live relay queue.
- Windows updater publishes both Relay and Worker before switching, retaining prior configuration.
- No Missions or Resume; existing authenticated Worker configuration remains intact.
## v1.3.2 — Auto-continue + live mobile missions (preview)

- Remove the mobile Pause/Resume/Refresh buttons for Continuous Missions; keep explicit Cancel.
- Poll the mission list, current status, running action and recent events automatically every 5 seconds while the page is visible.
- Safe incomplete or tool-free model turns automatically proceed to the next cycle, with a persisted 3-stall cap; terminate as blocked rather than requiring Resume.
- Separate real Worker progress from cached tool replies. Repeated unchanged lists/reads terminate blocked, not needs_review.
- Uncertain Worker actions still require human audit; never replay unknown write/build results.
- Recover restarted missions with no in-flight action automatically. Schema migration adds stall_cycles without removing prior conversations.
- Windows Relay-only incremental updater, Android APK version 14 and extended offline mission tests.

## v1.3.1 — Continuous Mission loop fix (preview)

- Persist bounded per-mission tool evidence, including real workspace.list filenames.
- Reuse unchanged listings, stop repeated listing loops with needs_review, and avoid misleading completion.
- Ghost and OAuth cycles receive prior evidence rather than path-only audit summaries.
- Add v1.3.1 updater and offline regression tests; pin SQLitePCLRaw.bundle_e_sqlite3 2.1.14.

## v1.3.0-preview — Continuous Missions + Ghost Agent Tools

- SQLite-backed mission queue with per-cycle checkpoints, audit, pause/resume/cancel, and safe post-restart review.
- Ghost local llama.cpp function-calling support with conservative prompt compacting and explicit `/agent` tasks.
- Mobile mission controls and safe read-only first test.
- Windows/Linux incremental upgrade scripts and offline mission persistence tests.

## v1.1 — Ghost Smart Context (preview)

- Local GGUF prompt budgeting and small extractive memory recap without deleting chat history.
- Incremental Ghost token streaming, SSE status/keepalive events, Android progress UI.
- Configurable Ghost output limit and request budget; existing OAuth/API flow unchanged.
- Fix legacy Worker `args` local variable name collision in public source.
- Windows service-only update helper with rollback on failed startup.

## 0.9.0 installer preview (2026-12-04)

- Windows guided setup script and Windows Service registration for the relay.
- Linux guided installer and systemd user-owned service.
- API-key and loopback Ghost/llama.cpp providers for phone relay chat (without requiring ChatGPT OAuth).
- Optional managed GGUF backend; NVIDIA GPU layers configurable, provider data never leaves host except via authenticated relay chat.
- Config storage outside source tree, separate tokens, local-only listener and optional Tailscale Serve.
- Existing sessions are retained; response streaming for API/Ghost is not yet token-incremental.
- Preview: needs actual Windows/Linux compilation and installation testing before public release.

# Changelog

## 0.8.0-preview (source preview)

- Added argument-driven CLI: interactive REPL, one-shot chat, OAuth management, model/provider override and help/version.
- Added provider-aware reasoning effort: Chat Completions `reasoning_effort`, Responses `reasoning.effort`, and an `auto` default that omits optional parameters.
- Added one-time compatibility retry if an OpenAI-compatible API explicitly rejects `reasoning_effort`.
- Neutralized personal agent and device names from public source, and renamed MAUI project to `NativoAgent.Mobile`.
- Introduced English-first README, security policy, contribution guide, deployment and API reasoning documentation.
- Kept the older version's relay/worker supervision, team and chat interfaces as experimental components.

## 0.7-preview

- Added worker heartbeats and process supervision, higher tool budgets, optional automatic team routing, and selectable/copyable MAUI chat bubbles.

## Earlier experimental versions

- Prototyped private relay, Playwright browser actions, Markdown memory, skills, a text-only team, and the multi-platform MAUI client.

## 1.0.0-installer-preview (2026-12-04)
- Integrated Windows and Linux installer Control Center with install/upgrade, Worker, Android APK, repair, uninstall and diagnostics menus.
- Publish and configure a self-contained remote Worker alongside host service and CLI; Windows interactive scheduled task and Linux user service/interactive launcher.
- Optional Chromium download for browser automation, preserving shell/approval safety defaults.
- Guided MAUI Android debug APK build with embedded .NET assemblies and Fast Deployment disabled; optional authorized ADB installation.
- Android USB pairing handshake with host confirmation; token stored through `SecureStorage` only after approval.
- Explicit keep-data-by-default uninstall flows and nondestructive repair checks.
- Documentation updated for local Ghost, private mobile access, security and remaining limitations.

## 1.2.0-agent-preview — 2026-12-07

- Added an explicit `/agent` mode that connects ChatGPT OAuth/compatible API function calls to a designated online desktop Worker.
- Added bounded, audited list/read/write/build operations on a specifically chosen project root. Writes make backups; build tools are allowlisted and require separate operator opt-in.
- Added a real loop that returns Worker tool results to the model before the next step. No execution claims without Worker results.
- Added Windows and Linux guided Agent Mode configuration, plus separate Relay+Worker upgrade scripts with rollback handling.
- Normal chat, Ghost GGUF chat, existing JSON sessions, mobile protocol, tokens and installed models are preserved.
- Known limitations: not a sandbox, no VM manager, no Ghost model tool loop, and .NET build still must be validated on a developer host.


