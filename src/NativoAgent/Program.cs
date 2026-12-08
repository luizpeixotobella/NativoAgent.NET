using NativoAgent;

try
{
    if (args.Length > 0 && args[0].Equals("sol", StringComparison.OrdinalIgnoreCase))
    {
        Environment.ExitCode = await SolCompilerCommand.RunAsync(args);
        return;
    }

    var options = CliOptions.Parse(args);
    if (options.Command == "help") { Console.WriteLine(CliOptions.Help); return; }
    if (options.Command == "version") { Console.WriteLine("NativoAgent.NET 0.9.0-installer-preview"); return; }

    if (options.Command.StartsWith("auth:", StringComparison.Ordinal))
    {
        using var auth = new ChatGptAuth();
        switch (options.Command)
        {
            case "auth:status": Console.WriteLine(auth.AccountLabel); break;
            case "auth:login": await auth.LoginAsync(false, false); Console.WriteLine(auth.AccountLabel); break;
            case "auth:login:new": await auth.LoginAsync(true, false); Console.WriteLine(auth.AccountLabel); break;
            case "auth:headless": await auth.LoginAsync(false, true); Console.WriteLine(auth.AccountLabel); break;
            case "auth:headless:new": await auth.LoginAsync(true, true); Console.WriteLine(auth.AccountLabel); break;
            case "auth:logout": await auth.LogoutAsync(); Console.WriteLine("Signed out."); break;
            default: throw new ArgumentException("Invalid auth command.");
        }
        return;
    }

    var settings = AgentSettings.FromEnvironment();
    if (options.Model is not null) settings = settings with { Model = options.Model };
    if (options.ApiUrl is not null)
    {
        if (!Uri.TryCreate(options.ApiUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            throw new ArgumentException("--api-url must use HTTPS, or HTTP on the loopback interface.");
        settings = settings with { ApiUrl = options.ApiUrl };
    }
    if (options.Reasoning is not null) settings = settings with { ReasoningEffort = options.Reasoning };
    if (options.RequireApproval is not null) settings = settings with { RequireApproval = options.RequireApproval.Value };

    var app = new AgentApp(settings, options.Provider, options.Model);
    if (options.Command == "chat") await app.RunPromptAsync(options.Prompt!);
    else await app.RunAsync();
}
catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException or IOException)
{
    Console.Error.WriteLine("Error: " + ex.Message);
    Environment.ExitCode = 1;
}
