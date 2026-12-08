namespace NativoAgent;

public sealed record RelayAgentToolCall(string Id, string Name, string Arguments);
public sealed record RelayAgentStep(string Text, IReadOnlyList<RelayAgentToolCall> Calls,
    IReadOnlyList<object> Continuation, bool Incomplete = false);
public sealed record AgentCycleResult(string Reply, int Calls, int Succeeded, bool NeedsContinuation,
    bool NeedsReview, bool Stopped, bool Blocked = false, bool Completed = false);
public sealed record RelayAgentAudit(DateTimeOffset AtUtc, string Tool, string Path, string Outcome);

// Native chat tools follow the original CLI design: use the actual host shell rather
// than forcing every operation through a project-specific file API. Worker-side
// remote-shell and approval settings continue to be enforced.
public static class RelayAgentTools
{
    private static object Param(string description) => new { type = "string", description };
    private static object Props(object fields, params string[] keys) =>
        new { type = "object", properties = fields, required = keys, additionalProperties = false };
    private sealed record Definition(string Name, string Description, object Parameters);
    private static readonly Definition[] Native =
    {
        new("run_command", "Execute a native PowerShell (Windows) or Bash (Linux) command on the authenticated Worker. Use it for files, searches, Git, builds, tests, and other authorized work. Absolute paths and normal OS permissions apply. The Worker starts in the configured project folder when available; commands may change location. Inspect actual output and continue. Do not send emails, publish, or perform irreversible actions unless explicitly asked.", Props(new { command = Param("Native command appropriate for the Worker OS") }, "command")),
        new("system_info", "Identify the actual Worker OS, machine and starting directory.", Props(new { })),
        new("browser_open", "Open a URL in the Worker browser.", Props(new { url = Param("HTTP or HTTPS URL") }, "url")),
        new("browser_read", "Read the Worker browser page.", Props(new { })),
        new("browser_click", "Click a browser element; only authorized external changes.", Props(new { selector = Param("CSS selector") }, "selector")),
        new("browser_fill", "Fill a browser field.", Props(new { selector = Param("CSS selector"), value = Param("Field value") }, "selector", "value"))
    };

    public static IReadOnlyList<object> Responses() => new object[]
    {
        new { type = "namespace", name = "nativo_worker",
            description = "Native computer tools on the connected authenticated Worker, with its existing OS permissions and shell authorization.",
            tools = Native.Select(d => new { type = "function", name = d.Name, description = d.Description,
                strict = true, parameters = d.Parameters }).ToArray() }
    };

    public static IReadOnlyList<object> ChatCompletions() => Native.Select(d => (object)new
    {
        type = "function", function = new { name = "worker_" + d.Name, description = d.Description, parameters = d.Parameters }
    }).ToArray();

    public static string Canonical(string name) => name switch
    {
        "nativo_worker.run_command" or "worker_run_command" or "run_command" or "local.run_command" => "shell.run",
        "nativo_worker.system_info" or "worker_system_info" or "system_info" => "system.info",
        "nativo_worker.browser_open" or "worker_browser_open" or "browser_open" => "browser.open",
        "nativo_worker.browser_read" or "worker_browser_read" or "browser_read" => "browser.read",
        "nativo_worker.browser_click" or "worker_browser_click" or "browser_click" => "browser.click",
        "nativo_worker.browser_fill" or "worker_browser_fill" or "browser_fill" => "browser.fill",
        _ => ""
    };
}

