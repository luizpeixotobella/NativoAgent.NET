# Ghost Smart Context — v1.1 Preview

## What was fixed

Before this update, the remote chat sent up to 16 previous messages plus a large local
workspace bundle, often exceeding small local model contexts. In addition, Ghost's
response was buffered in full before a single `delta` reached the phone.

With this patch:

- Ghost input uses a conservative **1300 approximate-token** prompt budget. The
  estimator uses UTF-8 bytes divided by two, **not the real GGUF tokenizer**. Leave a
  safety margin for chat-template wrappers and the model's output tokens.
- A short identity/user/memory excerpt and the newest conversation turns compete for
  this budget. Old user topics are represented by a small **extractive recap**. This is
  deliberately not an AI-authored summary and can omit facts. A future semantic
  summarizer can be implemented separately.
- The entire original JSON chat transcript is **never truncated or deleted**. The
  optional `CompactMemory` field is backwards-compatible with v1.0 JSON files.
- Current user text is **never silently cut**. If it cannot fit, the Relay reports an
  error asking the user to shorten it or adjust the configured budget.
- The local Ghost client uses OpenAI-compatible `stream: true` responses from
  `llama-server`, with a default `max_tokens` of **160**, relayed to the Android app
  as they arrive. If generation stops at the output limit, the user sees a notice. An SSE status update is emitted every 15 seconds.
- The Android client can show status events and allows 12 minutes per reply instead of
  the previous six. **Old Android APKs will still receive `delta` and `done` events.**
- ChatGPT OAuth and cloud API message construction are unchanged.

## Settings

Set these in the Relay host's **protected** `service.env` only if you need to tune them:

```text
NATIVO_GHOST_PROMPT_BUDGET_TOKENS=1300
NATIVO_GHOST_MAX_OUTPUT_TOKENS=160
```

For example, with a `llama-server --ctx-size 8192 --parallel 1`, you may gradually
increase the input budget. For a GTX 1050 Ti (4 GB), begin with the defaults and
measure latency/VRAM; a larger context may increase memory pressure and prompt
processing time. Do not set input + output budgets close to your real per-slot context.

## Windows upgrade without resetting your setup

1. Back up the protected service configuration and chat data. Keep the backup off GitHub.
2. Unzip the complete v1.1 source alongside your existing installation.
3. Run `Update-GhostSmartContext.cmd` **as administrator** from that folder.
4. The updater builds a new self-contained Relay release **before** stopping the old
   one. It changes only `NativoAgentRelay` executable path, then checks local health.
   On a failure after switching, it tries to restore the old executable path.
5. Your existing phone token, worker, workspace, Ghost process and Tailscale setup
   are not intentionally modified. The service is briefly restarted.
6. Optional: use Control Center's Android APK Builder to rebuild the mobile app if
   you want the on-screen progress/status improvements. Old APKs still work.

**This is an unsigned preview.** Run only after inspecting the files and making a backup.
The updater requires an already installed `NativoAgentRelay` Windows Service and a
.NET 10 SDK. It does not reconfigure the service account or API keys.

## Linux

The source also supports Linux. Use Control Center's Install / Upgrade against a backup
of `/etc/nativoagent/service.env` and the chat folder. You can also publish the Relay
and use your normal systemd release workflow. No automatic migration of service keys or
conversation files is required for this patch.

## Testing

Run the offline chat tests with .NET 10:

```powershell
dotnet run --project tests/NativoAgent.ChatTests/NativoAgent.ChatTests.csproj -c Release
```

Test with an existing local `llama-server`:

- First send `Reply only OK` in a new chat. The model should answer quickly.
- In a long chat, the prompt should remain bounded and the phone should display
  incoming text incrementally once the first model token arrives.
- If the model takes time to process its prompt, the phone should display a progress
  status rather than a silent wait.
- For the user's local `D:\GhostJI` Qwen3 model, keep the server on the configured
  loopback port; the Relay is the only component the phone contacts.

## Boundaries

The update **does not** guarantee subsecond answers for long tasks, fix slow CPU-bound
inference, provide semantic fact retrieval, or guarantee every older detail is recalled.
It does not change the Worker or allow new remote shell privileges. No secrets,
private workspaces, GGUF models or chat session exports belong in a public Git repo.
