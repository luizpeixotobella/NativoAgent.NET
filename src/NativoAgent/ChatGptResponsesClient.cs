using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace NativoAgent;

internal sealed class ChatGptResponsesClient : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private readonly ChatGptAuth _auth;
    public string ReasoningEffort { get; set; } =
        ReasoningSettings.Normalize(Environment.GetEnvironmentVariable("NATIVO_REASONING_EFFORT"));

    public ChatGptResponsesClient(ChatGptAuth auth)
    {
        _auth = auth;
    }

    // OAuth plan usage requires store=false, stream=true, and inline, grouped tools.
    public async Task<JsonDocument> CompleteAsync(IReadOnlyList<object> input, string instructions, string model, bool allowTools = true,
        Func<string, Task>? onTextDelta = null, CancellationToken cancellationToken = default,
        IReadOnlyList<object>? toolDefinitions = null)
    {
        string token = await _auth.AccessTokenAsync();
        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["input"] = input,
            ["instructions"] = instructions,
            ["store"] = false,
            ["stream"] = true
        };
        ReasoningSettings.ApplyToResponses(body, ReasoningEffort);
        if (allowTools)
        {
            body["tool_choice"] = "auto";
            body["tools"] = toolDefinitions ?? new object[]
            {
                new
                {
                    type = "namespace",
                    name = "local",
                    description = "Local tools on the current computer, without an additional sandbox.",
                    tools = new[]
                    {
                        new
                        {
                            type = "function",
                            name = "run_command",
                            description = "Execute PowerShell on Windows or Bash on Linux with the current user permissions. Can change or delete files; local approval is controlled by the application.",
                            strict = true,
                            parameters = new
                            {
                                type = "object",
                                properties = new
                                {
                                    command = new { type = "string", description = "Native shell command appropriate for the host OS." }
                                },
                                required = new[] { "command" },
                                additionalProperties = false
                            }
                        }
                    }
                },
                new
                {
                    type = "namespace",
                    name = "nativo_browser",
                    description = "Local web browsing with Playwright. Click and fill require approval when configured.",
                    tools = new object[]
                    {
                        new
                        {
                            type = "function", name = "open", description = "Open an HTTP or HTTPS URL in the managed browser.", strict = true,
                            parameters = new { type = "object", properties = new { url = new { type = "string" } }, required = new[] { "url" }, additionalProperties = false }
                        },
                        new
                        {
                            type = "function", name = "read", description = "Read the title, URL and text from the current browser page.", strict = true,
                            parameters = new { type = "object", properties = new { }, required = Array.Empty<string>(), additionalProperties = false }
                        },
                        new
                        {
                            type = "function", name = "click", description = "Click a CSS selector, subject to optional local approval.", strict = true,
                            parameters = new { type = "object", properties = new { selector = new { type = "string" } }, required = new[] { "selector" }, additionalProperties = false }
                        },
                        new
                        {
                            type = "function", name = "fill", description = "Fill a CSS-selected field, subject to optional local approval.", strict = true,
                            parameters = new { type = "object", properties = new { selector = new { type = "string" }, value = new { type = "string" } }, required = new[] { "selector", "value" }, additionalProperties = false }
                        }
                    }
                }
            };
        }
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/responses")
        {
            Content = JsonContent.Create(body)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage reply = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!reply.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Responses HTTP {(int)reply.StatusCode}; check provider configuration or relay logs.", null, reply.StatusCode);
        }
        using Stream stream = await reply.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        string? line;
        var eventData = new StringBuilder();
        JsonDocument? completed = null;
        while ((line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (eventData.Length != 0) eventData.Append('\n');
                eventData.Append(line[5..].TrimStart());
                continue;
            }
            if (line.Length != 0 || eventData.Length == 0) continue;
            string json = eventData.ToString();
            eventData.Clear();
            if (json == "[DONE]") break;
            using JsonDocument evt = JsonDocument.Parse(json);
            JsonElement root = evt.RootElement;
            string eventType = root.TryGetProperty("type", out var kind) ? kind.GetString() ?? "" : "";
            if (eventType == "response.output_text.delta" && onTextDelta is not null &&
                root.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.String)
                await onTextDelta(delta.GetString() ?? "");
            if (eventType == "response.incomplete" && toolDefinitions is not null && root.TryGetProperty("response", out var partial))
            {
                completed?.Dispose();
                completed = JsonDocument.Parse(partial.GetRawText());
                break;
            }
            if (eventType == "response.failed" || eventType == "response.incomplete")
                throw new InvalidOperationException($"Stream ended unsuccessfully: {json[..Math.Min(800, json.Length)]}");
            if (eventType == "response.completed" && root.TryGetProperty("response", out var response))
            {
                completed?.Dispose();
                completed = JsonDocument.Parse(response.GetRawText());
            }
            if (eventType == "error")
                throw new InvalidOperationException($"Stream error: {json[..Math.Min(800, json.Length)]}");
        }
        return completed ?? throw new HttpRequestException("Stream interrupted: response.completed was not received.");
    }

    public void Dispose() => _http.Dispose();
}


