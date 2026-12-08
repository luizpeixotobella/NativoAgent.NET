# Security policy

## Critical warning: unrestricted local execution

**NativoAgent.NET has NO sandbox.** PowerShell and Bash commands run with the permissions of the current operating-system user and can modify or remove files, install software, run network services and access readable private data. Local approval is **enabled by default**. Do not run as root/Administrator by default; do not disable approval on shared computers or publish the relay to the internet.

## Threat model and precautions

- Treat AI output, external web pages, shell output and third-party `SKILL.md` files as untrusted data. Prompt injection can lead to commands if approval is disabled.
- Use the private HTTPS overlay and distinct high-entropy operator and worker tokens. Keep the server bound to loopback.
- Shell/browser execution is a separate worker capability; relay chat does not directly expose those tools to the AI.
- Keep OAuth profiles, keys, private chats and workspaces outside Git. Avoid sharing logs, screenshots or bug reports containing secrets.
- OAuth access uses locally stored credentials and can depend on provider eligibility and refresh policies. If compromised, revoke access with the provider and remove the local profile.
- The relay remains an experimental single-operator service with an in-memory task queue, not a hardened multi-tenant platform. It has no production-level account separation, durable job journal or independent audit.
- Attachment parsers may use external tools; keep them patched and process untrusted files on non-critical systems.
- Any shell or tool output passed to an AI provider may leave the host. Review what you ask the agent to inspect.

## Reporting vulnerabilities

Do not put secrets or exploit details in public issues. Use the GitHub private vulnerability reporting feature if enabled by the repository owner.


## Service installer (0.9 preview)

The guided service installers must be run only from a source archive or release you trust.
They require administrator/sudo privileges to create OS services, never open a public relay
port, and store phone/worker credentials in restrictive local files outside the repository.
On Windows the Relay service runs with LocalSystem privileges; remote shell remains disabled
by default and model chat never executes OS tools. Never enable remote tools on a computer
you do not trust. On Linux the service runs as the installing non-root account.

Avoid sharing the phone token or OAuth profile. Rerunning the installer should preserve existing
tokens unless administrators manually revoke them. Consider rotating credentials when a device
is lost. Tailscale Serve is private; do not substitute public Funnel without a separate security
review. The optional Ghost model provider must listen only on loopback.
