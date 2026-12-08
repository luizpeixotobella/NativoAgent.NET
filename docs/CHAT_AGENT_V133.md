# NativoAgent.NET v1.3.3 — Autonomous Chat Agent (preview)

## What changed

- Removed the Missions UI, MissionSupervisor, MissionStore and `/api/missions` endpoints.
- Agent Mode in the chat starts a background run, surviving Android disconnections.
- No `blocked`, `needs_review`, `Resume` or repetition guard for ordinary tool calls.
- Live status updated automatically every 5 seconds; **Parar agente** cancels the run.
- The Relay retains compact tool evidence between batches under `NATIVO_CHAT_DIR/agent-runs`.
- Individual model batches have bounded context, but the overall chat request has no fixed cycle limit.
- Existing Worker access scopes and file permissions remain unchanged.

## Important limitations

- This is a **preview**: compile and test on Windows .NET 10 before upgrading.
- If the Relay restarts during work, the old run is marked `interrupted` rather than claiming success. Start a new chat request after checking the Worker log; no Resume control is required.
- If a tool times out after dispatch, verify the real file state before asking for new changes.
- Repeated list/read/build calls are allowed. A smaller local GGUF may nevertheless loop. Use **Parar agente** when necessary.
- Agent Mode is enabled by default after Connect if the Worker/provider is configured. Turn it off for ordinary chat.
- Only one background agent per conversation at a time. Old chat history and agent audits are preserved.
- Legacy Mission SQLite files stay on disk for rollback but are not used by the new Relay.

## Windows upgrade

1. Stop the old mission agent and verify no Worker file edit/build is in progress. Back up the SolOS and Relay config.
2. Extract the complete ZIP to `%USERPROFILE%\V133\NativoAgent.NET`.
3. Build both:

```powershell
dotnet build src\NativoRelay.Server\NativoRelay.Server.csproj -c Release
dotnet build apps\NativoAgent.Mobile\NativoAgent.Mobile.csproj -f net10.0-android -c Debug -p:AndroidPackageFormats=apk -p:EmbedAssembliesIntoApk=true -p:AndroidEnableFastDeployment=false
```

4. Run `Update-ChatAgent.cmd` as administrator. It publishes before switching Windows service, with rollback on failure.
5. Worker and Ghost JI model are not replaced. Use `llama-server --jinja` if your Ghost model supports tool templates.
6. Update the Samsung APK with `adb install -r <your-Signed.apk>`; do not uninstall the older app.
7. Verify `http://127.0.0.1:6060/api/health` says `1.3.3-chat-agent-preview`.
8. Open Android Chat, enable Agent Mode and request a task in the authorized project.

## Authenticated endpoints

- `POST /api/chat/sessions/{id}/agent` with `{ "message": "Task" }` starts in background.
- `GET /api/chat/sessions/{id}/agent` returns status, tool counts, last action and rolling evidence.
- `POST /api/chat/sessions/{id}/agent/stop` with `{}` requests stop.

Traditional chat `/messages` and `/stream` endpoints remain; explicit legacy `/agent` in those endpoints still uses a single-batch budget. Android Agent Mode now uses the new background endpoint with no overall cycle cap.

## Linux upgrade

The same Relay-only switch is available as `installers/linux/upgrade-chat-agent.sh`. Build and verify .NET 10 first, then run from the project root on the Linux host; this does not touch Worker configuration.
