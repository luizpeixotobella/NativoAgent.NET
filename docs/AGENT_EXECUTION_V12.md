# NativoAgent.NET v1.2 — Scoped Agent Execution (technical preview)

## What changed

The **normal chat remains text-only**. An operator explicitly starts an action turn by typing:

```text
/agent Examine the kernel sources, make one small change, run the build, and report the actual results.
```

The relay now accepts real function calls from **ChatGPT OAuth (Responses)** or a tool-compatible **OpenAI Chat Completions API** model. It dispatches only four permitted actions to a named, live Worker:

| Model tool | Worker action | Permission | Effect |
| --- | --- | --- | --- |
| `list` | `workspace.list` | Agent enabled | List project files |
| `read` | `workspace.read` | Agent enabled | Read UTF-8 source files |
| `write` | `workspace.write` | Explicit write opt-in and optional Worker desktop approval | Atomic source update; backup of previous file |
| `build` | `workspace.build` | Explicit build opt-in and optional Worker desktop approval | `dotnet build/test`, `cmake --build`, `ctest`, `make`, `ninja` in project directory |

The model receives the **actual Worker result**, can issue another tool call, and must finish with an evidence-based summary. The agent has a bounded tool budget (8 by default), no automatic retries of uncertain jobs and no implicit access to VM sessions. The session JSON retains the user request, final answer and a compact per-action audit; raw model tool results are not included in the saved audit.

**The Ghost GGUF chat remains available without tool execution in this preview.** Its current small local model is not assumed to provide reliable structured tool calling. Use ChatGPT OAuth or a tool-capable API for `/agent` tasks. Changing models alone does not enable tools: you must configure the relay and Worker.

## Windows upgrade (keep existing conversations, tokens and Ghost)

1. Back up `%PROGRAMDATA%\NativoAgent` and the actual source project folder. Leave `D:\GhostJI` intact.
2. Extract the **complete v1.2 source** into a NEW directory, e.g. `%USERPROFILE%\V12\NativoAgent.NET`.
3. Close the manually started desktop Worker (if running). Right-click **`Update-AgentExecution.cmd`** and run it **as administrator**. It publishes both Relay and Worker before switching the service, checks `/api/health` for `1.2-agent-preview`, and attempts rollback on failure.
4. Run `Configure-Agent-Mode.cmd` as administrator (or Control Center option **7**). Select the specific SolOS Aurora source folder, not the whole `.openclaw` tree; separately permit writes and builds. The default is read/list only.
5. Reopen the **NativoAgent Worker** shortcut. Confirm the configured project root is shown and the Relay status reports `toolsEnabled: true`.
6. The existing Samsung APK can send `/agent` messages. It does not need reinstalling for this endpoint.

Service configuration: `%PROGRAMDATA%\NativoAgent\service.env`

```text
NATIVO_AGENT_MODE=on
NATIVO_AGENT_DEVICE=<device-id from worker.env>
NATIVO_AGENT_ALLOW_WRITE=off
NATIVO_AGENT_ALLOW_BUILD=off
NATIVO_AGENT_MAX_CALLS=8
```

Worker configuration: `%LOCALAPPDATA%\NativoAgent\worker.env`

```text
NATIVO_AGENT_PROJECT_ROOT=C:\Your\Narrow\Project\Source
NATIVO_REMOTE_APPROVAL=on
```

This preview does **not** require general-purpose remote shell; keep `NATIVO_REMOTE_SHELL=off` unless you separately need and understand it. On a headless Worker, local approval cannot be displayed, so writes/builds will be denied unless its operator explicitly configured auto-approval. Do not run untrusted project build scripts with auto-approval.

## Linux upgrade

Run `bash installers/linux/upgrade-agent-execution.sh` from a full source checkout. It publishes server/worker binaries and attempts to restore the previous systemd unit if the health check fails. Then use Control Center option 7 (`bash installers/linux/setup-agent-mode.sh`) for scoped project permissions and restart the Worker (user service or interactive launcher). Backup both `/etc/nativoagent/service.env` and the actual project before installing.

## Important limitations

- **Not a sandbox**. Builds can execute arbitrary project code with Worker account privileges. Use a dedicated, low-privilege OS account or VM for untrusted code.
- **No automatic VM control**. For an offline Linux VM experiment, run a dedicated Worker **inside that VM**, with a project root in its temporary working directory. Verify CPU-only mode and network isolation in the VM before starting a task. The host Worker cannot certify those properties.
- **No unrestricted shell commands** through `/agent`. The legacy manual task interface may expose additional operations if an operator separately enables them.
- **No Ghost GGUF tool loop in this preview**; ordinary local Ghost chat continues normally.
- **No background execution after the response**. If the phone disconnects after the Worker started an action, its result may need inspection through Worker logs. Pending jobs are cancelled before dispatch when possible; running jobs are not automatically retried.
- This package has not been compiled on .NET in the artifact environment. **Build and verify on Windows/Linux before using it on important repositories or publishing a stable release.**

## Smoke tests

```powershell
dotnet build src\NativoRelay.Server\NativoRelay.Server.csproj -c Release
dotnet build src\NativoRelay.Worker\NativoRelay.Worker.csproj -c Release
dotnet run --project tests\NativoAgent.ChatTests\NativoAgent.ChatTests.csproj
dotnet run --project tests\NativoAgent.WorkerTests\NativoAgent.WorkerTests.csproj
```

First run `/agent List the project root and report only observed filenames.`. Check the audit in session JSON. Then test a small throwaway source file before turning on writes or builds for a real project.
