# Architecture overview

- **Agent CLI** (`src/NativoAgent`): environment and argument configuration, Chat Completions client, ChatGPT OAuth Responses client, workspace, team and skills.
- **Browser** (`src/NativoAgent.Browser`): managed Playwright Chromium profile, independent from the user's default browser.
- **Server** (`src/NativoRelay.Server`): ASP.NET Core private relay, authenticated endpoints, stored JSON chat sessions and job dispatch.
- **Worker** (`src/NativoRelay.Worker`): polls for tasks over outbound HTTPS, supervises remote actions, tracks long-lived processes and sends heartbeats.
- **Mobile app** (`apps/NativoAgent.Mobile`): .NET MAUI front end for Android and Windows with selectable responses, copy and history navigation.

The server maintains its job queue in memory; it is not yet a durable distributed scheduler. Chat sessions are stored as JSON files outside the repository. The optional team is a sequence of **logical, text-only roles** (researcher → writer → reviewer), not independently running agents with tool access.

The `NATIVO_*` environment variable prefix and private on-disk authentication directories are kept stable for backward configuration compatibility. A new default workspace identity is generic; existing private `IDENTITY.md` files are never rewritten.
