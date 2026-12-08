# Publish NativoAgent.NET on GitHub

This project is a **source preview**, not a production-ready release. Perform a real local build and inspect the source **before** creating a public repository.

## 1. Run local validation

From the repository root, with the .NET 10 SDK installed:

```powershell
dotnet build src/NativoAgent/NativoAgent.csproj -c Release
dotnet build src/NativoRelay.Server/NativoRelay.Server.csproj -c Release
dotnet build src/NativoRelay.Worker/NativoRelay.Worker.csproj -c Release
dotnet run --project tests/NativoAgent.WorkspaceTests/NativoAgent.WorkspaceTests.csproj
dotnet run --project tests/NativoAgent.ChatTests/NativoAgent.ChatTests.csproj
dotnet run --project tests/NativoAgent.CliTests/NativoAgent.CliTests.csproj
dotnet run --project src/NativoAgent/NativoAgent.csproj -- --help
python scripts/verify-public-source.py
```

The MAUI app requires a configured MAUI/Android toolchain and should be built separately. Test API reasoning settings using an account and a model you are authorized to use. A successful CLI build alone does not prove OAuth or MAUI compatibility.

## 2. Manually review private material

Before pushing, check that your checkout contains **none** of these items:

- Real API keys, OAuth credential caches, authorization headers, `.env` files, or exported login sessions
- Personal Markdown workspaces (`USER.md`, `MEMORY.md`, `DREAMS.md`), local agent histories, databases, or screenshots
- Personal device names, private DNS names, internal IP addresses, hardware identifiers, or SSH keys
- Local installations/build outputs, generated binaries, debug dumps, and IDE user profiles

Run `git status --short` and `git ls-files` as a final check, and manually inspect the staged diff with `git diff --cached` before committing. The bundled screening script is heuristic and **cannot guarantee** the absence of secrets.

## 3. Create and push a new public repository

Create an **empty** GitHub repository named `NativoAgent.NET` in your chosen organization/account (without generating a README or license). Then:

```bash
git init
git add .
git diff --cached --stat
git diff --cached
git commit -m "Initial public preview of NativoAgent.NET"
git branch -M main
git remote add origin https://github.com/YOUR_ACCOUNT/NativoAgent.NET.git
git push -u origin main
```

Use GitHub's normal authentication flow; do not put access tokens in the command line. If the project is already tracked by Git, inspect `git remote -v` and its history rather than replacing existing history. Scrub any secrets from the **entire Git history**, not just the latest commit, before making the repository public.

## 4. Improve discovery

Recommended GitHub repository description:

> Local-first .NET AI agent with a CLI, Markdown memory, skills, Playwright browsing, private relay, and native clients.

Suggested topics: `dotnet`, `csharp`, `ai-agent`, `cli`, `playwright`, `local-first`, `multi-agent`, `maui`, `open-source`.

Add a screenshot only when it contains test data and no identifying paths, credentials, or private endpoints. Link to the author's website in the README, but verify the intended URL and review the destination first. Consider opening focused `good first issue` tasks for developer onboarding, integration tests, and MAUI accessibility.

## 5. Verify after publishing

Confirm that GitHub Actions builds pass on **Windows and Ubuntu** and that cloned copies can run `--help` without credentials. Test API compatibility using a non-secret demo model configuration and verify the security reporting instructions in `SECURITY.md`. Do not tag a stable v1.0 release until OAuth, relay, GUI, and security behavior have been tested independently.
