using NativoAgent;
using System.Text.Json;

static void Check(bool ok, string reason)
{
    if (!ok) throw new InvalidOperationException(reason);
}

Check(ReasoningSettings.Normalize(null) == "auto", "Default effort must be auto");
Check(ReasoningSettings.Normalize("HIGH") == "high", "Effort should normalize case");
foreach (string value in new[] { "none", "minimal", "low", "medium", "high", "xhigh", "max" })
    Check(ReasoningSettings.Normalize(value) == value, "Unexpected reasoning value " + value);
try { ReasoningSettings.Normalize("thought-chains"); throw new InvalidOperationException("Invalid effort accepted"); }
catch (ArgumentException) { }
Check(ReasoningSettings.IsUnsupportedParameter("Unknown parameter reasoning_effort", "reasoning_effort"),
    "Unsupported parameter should be recognized");
Check(!ReasoningSettings.IsUnsupportedParameter("Other error", "reasoning_effort"),
    "Unrelated errors must not trigger a retry");
var cli = CliOptions.Parse(new[] { "chat", "Check this code", "--provider", "api", "--model", "example-model", "--reasoning", "medium" });
Check(cli.Command == "chat" && cli.Prompt == "Check this code", "Chat command not parsed");
Check(cli.Provider == "api" && cli.Model == "example-model" && cli.Reasoning == "medium", "CLI overrides not parsed");
Check(CliOptions.Parse(new[] { "auth", "headless" }).Command == "auth:headless", "Headless auth not parsed");
Check(CliOptions.Parse(new[] { "--help" }).Command == "help", "--help not parsed");
var body = new Dictionary<string, object?>();
ReasoningSettings.ApplyToChat(body, "auto");
Check(!body.ContainsKey("reasoning_effort"), "Auto must omit reasoning_effort");
ReasoningSettings.ApplyToChat(body, "high");
Check((string?)body["reasoning_effort"] == "high", "Chat Completions reasoning_effort field missing");
ReasoningSettings.ApplyToResponses(body, "medium");
using var serialized = JsonDocument.Parse(JsonSerializer.Serialize(body));
Check(serialized.RootElement.GetProperty("reasoning").GetProperty("effort").GetString() == "medium",
    "Responses reasoning.effort field missing");
ReasoningSettings.ApplyToResponses(body, "auto");
Check(!body.ContainsKey("reasoning"), "Auto must omit Responses reasoning object");
Console.WriteLine("OK: CLI options and reasoning payload validation.");
