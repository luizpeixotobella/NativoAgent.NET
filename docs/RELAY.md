# Private relay and worker

**Experimental. Do not expose the server directly to the public internet.** Use loopback for Kestrel, then a private HTTPS overlay (such as Tailscale Serve), and strong distinct operator/worker tokens.

## Components

- `src/NativoRelay.Server`: private ASP.NET Core API, chat sessions, task queue and attachments.
- `src/NativoRelay.Worker`: outbound-only worker process for local browser, GPU/system queries and selected actions.
- `src/NativoRelay.Worker/BackgroundProcessSupervisor.cs`: explicitly managed long-running programs.
- `apps/NativoAgent.Mobile`: native MAUI client for Windows and Android.

## Configuration

See `.env.relay.example` for names. Provide at least `NATIVO_RELAY_PHONE_TOKEN` and `NATIVO_RELAY_WORKER_TOKEN` as **different random values of at least 32 characters**. Store them outside the source checkout in an appropriately secured environment/service secret store. Set `NATIVO_RELAY_URL` on workers to your own private HTTPS URL and `NATIVO_RELAY_DEVICE` to a neutral node ID like `worker-01`.

`NATIVO_REMOTE_SHELL=off` is the secure default. Local worker approval is on by default. Do not expose the operator token in sample scripts, public screenshots or issue reports.

## Long-running programs

Use `process.start` for a server (for example local inference) or a visible VM that needs to remain open. Use `process.status` to check it and `process.stop` to request controlled termination. Foreground `shell.run` expects a command to complete and has a timeout. The supervisor cannot recover all OS-level process failures; test with expendable workloads first.

## Compatibility

The server's chat endpoint does not grant shell/browser tools to the AI. The worker action endpoint is separate and requires authenticated calls and explicit security controls. A multi-user, internet-facing service would need accounts, authorization scopes, persistent queueing, rate limiting and audit logging beyond this preview.
