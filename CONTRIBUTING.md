# Contributing to NativoAgent.NET

Thank you for helping improve this .NET agent! Open focused issues or pull requests with an explanation of the use case and expected behavior.

- Keep Windows and Linux builds working; use .NET 10.
- Follow the existing `NATIVO_*` environment naming convention for backward compatibility.
- Write **English** docs, user-facing messages, sample output and comments.
- Add tests for new CLI options, API request fields and relay actions.
- Keep default approval on; do not silently widen remote shell permissions or provider access.
- Avoid unnecessary dependencies in the core CLI.
- Run `dotnet build NativoAgent.NET.slnx -c Release` and offline test projects before requesting review.
- Do not commit API keys, OAuth profiles, private memory/workspaces, service hostnames, device names, production logs, credentials or personal files.

Please consult [SECURITY.md](SECURITY.md) before contributing changes to tool execution, authorization or networking.
