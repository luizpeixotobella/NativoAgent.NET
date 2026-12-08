# Command-line interface

The executable can be published as `nativoagent`. For a source checkout, invoke it with `dotnet run --project src/NativoAgent/NativoAgent.csproj --` and then pass the arguments.

| Command | Purpose |
| --- | --- |
| `nativoagent --help` | Display CLI help |
| `nativoagent --version` | Print the package version |
| `nativoagent repl` | Start the interactive agent |
| `nativoagent chat "prompt"` | One-shot prompt, exit when complete |
| `nativoagent auth status` | Show ChatGPT connection status |
| `nativoagent auth login` | Browser OAuth sign-in |
| `nativoagent auth headless` | OAuth sign-in over SSH port forwarding |
| `nativoagent auth logout` | Remove stored account connection |

Options can appear before or after a command: `--provider api|chatgpt`, `--model ID`, `--api-url URL`, `--reasoning auto|none|minimal|low|medium|high|xhigh|max`, `--approval on|off`.

## API access

`NATIVO_API_KEY` or `OPENAI_API_KEY` supplies the key. `NATIVO_API_URL` defaults to `https://api.openai.com/v1/chat/completions`. `NATIVO_MODEL` defaults to `gpt-4.1-mini`; set a suitable model for your own backend. An arbitrary OpenAI-compatible server may reject the optional reasoning field; use `auto` for the broadest compatibility.

## OAuth access

`nativoagent auth login` opens a local browser. For a headless remote host, use `nativoagent auth headless` and forward the callback loopback port securely over SSH. The command prints the port and URL; follow its instructions without publishing callback codes. OAuth access depends on account eligibility and current provider rules.

## Interactive commands

Use `/help` inside the REPL for workspace, memory, skill, browser and team commands. `/reasoning` reports the current effort; `/reasoning high` changes it for later requests. `/provider api` switches to the configured API key; `/provider chatgpt` switches to OAuth, if signed in. `/approve on` is strongly recommended.

## Safety

The native shell has no sandbox. Approval is **on by default**; disabling it allows AI-selected commands to execute with the permissions of the currently logged-in OS user. Never run as administrator/root for convenience and never expose the local command surface to the public internet.
