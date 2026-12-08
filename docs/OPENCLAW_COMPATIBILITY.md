# OpenClaw-style workspace compatibility

NativoAgent.NET can read a Markdown workspace containing `IDENTITY.md`, `SOUL.md`, `AGENTS.md`, `USER.md`, `MEMORY.md`, daily `memory/YYYY-MM-DD.md`, and `HEARTBEAT.md`. It can inventory `SKILL.md` instructions and offers a separate optional relay bridge.

This is **file-level compatibility**, not binary compatibility with the OpenClaw runtime, official nodes, login flows or plugins. Team roles are text-only sequential passes. Workspace content is untrusted and does not authorize shell execution by itself.

Set `NATIVO_WORKSPACE` to a private folder or choose one inside the interactive CLI with `/workspace use`. Never commit real workspace contents, personal notes or OAuth credential files. The default workspace template now uses the neutral name **NativoAgent**; existing user identity files are preserved.
