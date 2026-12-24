using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace NativoAgent;

internal sealed class ChatClient : IDisposable
{
    private readonly AgentSettings _settings;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public ChatClient(AgentSettings settings)
    {
        _settings = settings with { ApiKey = GhostLocal.Key(settings.ApiUrl, settings.ApiKey) };
        if (GhostLocal.Matches(settings.ApiUrl)) _http.Timeout = TimeSpan.FromMinutes(15);
        ReasoningEffort = settings.ReasoningEffort;
    }

    public string ReasoningEffort { get; set; } = "auto";

    public async Task<JsonDocument> CompleteAsync(List<Dictionary<string, object?>> messages, bool allowTools = true)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = _settings.Model,
            ["messages"] = messages
        };
        if (allowTools)
        {
            payload["tools"] = new object[]
            {
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "run_command",
                        description = "Run a native command on the host. PowerShell on Windows, Bash on Linux. No sandbox; current user permissions apply.",
                        parameters = new
                        {
                            type = "object",
                            properties = new
                            {
                                command = new { type = "string", description = "Native shell command appropriate for the host operating system." }
                            },
                            required = new[] { "command" },
                            additionalProperties = false
                        }
                    }
                },
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "browser_open",
                        description = "Open an HTTP/HTTPS URL in the local managed browser.",
                        parameters = new { type = "object", properties = new { url = new { type = "string" } }, required = new[] { "url" }, additionalProperties = false }
                    }
                },
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "browser_read",
                        description = "Read the title, URL and text from the current browser page.",
                        parameters = new { type = "object", properties = new { }, required = Array.Empty<string>(), additionalProperties = false }
                    }
                },
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "browser_click",
                        description = "Click a CSS selector on the current page (local approval when enabled).",
                        parameters = new { type = "object", properties = new { selector = new { type = "string" } }, required = new[] { "selector" }, additionalProperties = false }
                    }
                },
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "browser_fill",
                        description = "Fill a field identified by a CSS selector (local approval when enabled).",
                        parameters = new { type = "object", properties = new { selector = new { type = "string" }, value = new { type = "string" } }, required = new[] { "selector", "value" }, additionalProperties = false }
                    }
                }
            };
            payload["tool_choice"] = "auto";
        }

        if (GhostLocal.Matches(_settings.ApiUrl)) GhostLocal.Prepare(_settings.ApiUrl, payload);
        else ReasoningSettings.ApplyToChat(payload, ReasoningEffort);

        using var request = new HttpRequestMessage(HttpMethod.Post, _settings.ApiUrl)
        {
            Content = JsonContent.Create(payload)
        };
        if (!string.IsNullOrWhiteSpace(_settings.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);
        using HttpResponseMessage response = await _http.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode && (int)response.StatusCode == 400 &&
            payload.ContainsKey("reasoning_effort") && ReasoningSettings.IsUnsupportedParameter(text, "reasoning_effort"))
        {
            // Keep local/OpenAI-compatible backends working. Never downgrade silently.
            Console.Error.WriteLine("[reasoning] This endpoint rejected reasoning_effort; retrying once with the provider default.");
            payload.Remove("reasoning_effort");
            using var retry = new HttpRequestMessage(HttpMethod.Post, _settings.ApiUrl) { Content = JsonContent.Create(payload) };
            if (!string.IsNullOrWhiteSpace(_settings.ApiKey))
                retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey);
            using HttpResponseMessage retryResponse = await _http.SendAsync(retry);
            string retryText = await retryResponse.Content.ReadAsStringAsync();
            if (!retryResponse.IsSuccessStatusCode)
                throw new HttpRequestException($"API HTTP {(int)retryResponse.StatusCode}; inspect provider configuration.");
            return JsonDocument.Parse(retryText);
        }
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"API HTTP {(int)response.StatusCode}; inspect provider configuration.");
        return JsonDocument.Parse(text);
    }

    public void Dispose() => _http.Dispose();
}
