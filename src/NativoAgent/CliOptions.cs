namespace NativoAgent;

public sealed record CliOptions(string Command, string? Prompt, string? Provider,
    string? Model, string? ApiUrl, string? Reasoning, bool? RequireApproval)
{
    public static CliOptions Parse(string[] args)
    {
        string command = "repl";
        string? provider = null, model = null, url = null, reasoning = null, prompt = null;
        bool? approval = null;
        var remaining = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string Value()
            {
                if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"Missing value for {arg}.");
                return args[i];
            }
            switch (arg)
            {
                case "--help": case "-h": return new("help", null, null, null, null, null, null);
                case "--version": case "-v": return new("version", null, null, null, null, null, null);
                case "--provider":
                    provider = Value().ToLowerInvariant();
                    if (provider is not ("chatgpt" or "api")) throw new ArgumentException("Provider must be 'api' or 'chatgpt'.");
                    break;
                case "--model": model = Value(); break;
                case "--api-url": url = Value(); break;
                case "--reasoning": reasoning = ReasoningSettings.Normalize(Value()); break;
                case "--approval":
                    string flag = Value().ToLowerInvariant();
                    if (flag is not ("on" or "off")) throw new ArgumentException("--approval requires on or off.");
                    approval = flag == "on";
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"Unknown option: {arg}");
                    remaining.Add(arg);
                    break;
            }
        }
        if (remaining.Count > 0)
        {
            command = remaining[0].ToLowerInvariant();
            if (command is "chat" or "ask")
            {
                if (remaining.Count < 2) throw new ArgumentException("Usage: nativoagent chat <prompt> [options]");
                prompt = string.Join(' ', remaining.Skip(1));
                command = "chat";
            }
            else if (command == "auth")
            {
                if (remaining.Count < 2 || remaining.Count > 3) throw new ArgumentException("Usage: nativoagent auth <status|login|headless|logout>");
                command = "auth:" + remaining[1].ToLowerInvariant();
                if (remaining.Count == 3 && remaining[2] != "new") throw new ArgumentException("Only 'new' is valid after the auth action.");
                if (remaining.Count == 3) command += ":new";
            }
            else if (command != "repl" || remaining.Count != 1)
                throw new ArgumentException($"Unknown command: {string.Join(' ', remaining)}");
        }
        return new(command, prompt, provider, model, url, reasoning, approval);
    }

    public static string Help => """
    NativoAgent.NET - local-first AI agent and private relay (.NET 10)

    USAGE
      nativoagent repl [options]                  Interactive console (default)
      nativoagent chat "your question" [options]    Single prompt, then exit
      nativoagent auth status                     Account connection status
      nativoagent auth login                      Sign in with ChatGPT in the browser
      nativoagent auth headless                   Sign in through SSH port forwarding
      nativoagent auth logout                     Remove stored ChatGPT credentials
      nativoagent sol compile <python> <solc.py> <source> <new-output>   Compile Sol to LLVM IR locally
      nativoagent --version

    OPTIONS
      --provider api|chatgpt                      Choose API key or ChatGPT OAuth
      --model <model-id>                          Select model for either provider
      --api-url <url>                             Chat Completions-compatible endpoint
      --reasoning auto|none|minimal|low|medium|high|xhigh|max
                                                  Auto (default) omits the API field
      --approval on|off                           Require local approval (default on)
      --help, -h                                  Show this help

    ENVIRONMENT
      NATIVO_API_KEY / OPENAI_API_KEY             API credential
      NATIVO_MODEL                               API model ID
      NATIVO_API_URL                             Chat Completions-compatible endpoint
      NATIVO_CHATGPT_MODEL                       OAuth model ID
      NATIVO_REASONING_EFFORT                     Reasoning effort; default auto
      NATIVO_WORKSPACE                            Markdown workspace folder
      NATIVO_APPROVAL                             Local command approval: on/off

    Examples:
      nativoagent chat "Explain this repository" --provider api --reasoning medium
      nativoagent chat "Review this patch" --provider chatgpt --model <supported-model-id>
      nativoagent repl --reasoning auto

    Warning: local shell commands execute WITHOUT a sandbox. Do not run as admin/root.
    """;
}
