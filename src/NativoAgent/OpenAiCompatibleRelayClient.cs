using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace NativoAgent;

/// <summary>
/// Enables the same remote/mobile relay chat to use API-key or local GGUF backends.
/// Model inference and API credentials remain exclusively on the relay host.
/// Tool permissions remain enforced by AgentWorkerBridge and ScopedWorkspace.
/// </summary>
internal sealed class OpenAiCompatibleRelayClient : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private readonly string _apiUrl = Environment.GetEnvironmentVariable("NATIVO_RELAY_API_URL") ??
        Environment.GetEnvironmentVariable("NATIVO_API_URL") ?? "https://api.openai.com/v1/chat/completions";
    private readonly string? _apiKey = Environment.GetEnvironmentVariable("NATIVO_RELAY_API_KEY") ??
        Environment.GetEnvironmentVariable("NATIVO_API_KEY") ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");
    private readonly string _ghostUrl = Environment.GetEnvironmentVariable("NATIVO_GHOST_URL") ??
        "http://127.0.0.1:8181/v1/chat/completions";
    private readonly string _apiModel = Environment.GetEnvironmentVariable("NATIVO_RELAY_MODEL") ??
        Environment.GetEnvironmentVariable("NATIVO_MODEL") ?? "gpt-4.1-mini";
    private readonly string _reasoning = ReasoningSettings.Normalize(
        Environment.GetEnvironmentVariable("NATIVO_REASONING_EFFORT"));

    public async Task<bool> GhostIsResponsiveAsync(CancellationToken cancellationToken)
    {
        if (!UriValid(_ghostUrl)) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            var origin = new Uri(_ghostUrl).GetLeftPart(UriPartial.Authority);
            var key = GhostLocal.Key(_ghostUrl, null);
            async Task<HttpResponseMessage> ProbeAsync(string path)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, origin + path);
                if (key is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                return await _http.SendAsync(request, timeout.Token);
            }
            using HttpResponseMessage check = await ProbeAsync("/health");
            if (check.IsSuccessStatusCode) return true;
            // Some OpenAI-compatible backends don't expose llama.cpp's /health.
            using HttpResponseMessage models = await ProbeAsync("/v1/models");
            return models.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException or IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
        { return false; }
    }

    public bool Configured => UriValid(_apiUrl) &&
        (!string.IsNullOrWhiteSpace(_apiKey) || Uri.TryCreate(_apiUrl, UriKind.Absolute, out var uri) && uri.IsLoopback);
    public string Model(string provider) => provider == "ghost" ? "ghost" : _apiModel;

    public async Task<string> CompleteAsync(string provider, IReadOnlyList<object> history,
        string instructions, Func<string, Task>? onTextDelta, CancellationToken cancellationToken)
    {
        string url = provider == "ghost" ? _ghostUrl : _apiUrl;
        if (!UriValid(url)) throw new InvalidOperationException("Provider URL must use HTTPS or loopback HTTP.");
        var messages = new List<object> { new { role = "system", content = instructions } };
        foreach (object item in history)
        {
            // The OAuth Responses API accepts image/file input parts. Those are not
            // portable to arbitrary OpenAI-compatible chat backends; fail explicitly.
            using JsonDocument parsed = JsonDocument.Parse(JsonSerializer.Serialize(item));
            JsonElement obj = parsed.RootElement;
            if (!obj.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
                throw new NotSupportedException("This provider currently supports text-only chat; use OAuth for attachments.");
            messages.Add(item);
        }
        var payload = new Dictionary<string, object?>
        {
            ["model"] = Model(provider),
            ["messages"] = messages,
            ["stream"] = false
        };
        if (provider == "api" && !GhostLocal.Matches(url)) ReasoningSettings.ApplyToChat(payload, _reasoning);
        if (provider == "ghost")
            payload["max_tokens"] = GhostSmartContext.ReadOutputLimit();
        // llama.cpp supports OpenAI-compatible SSE chunks. Relay them incrementally,
        // rather than buffering the entire local model response for minutes.
        if (provider == "ghost" && onTextDelta is not null)
        {
            payload["stream"] = true;
            return await StreamGhostAsync(url, payload, onTextDelta, cancellationToken);
        }
        string raw = await PostAsync(url, payload, provider, cancellationToken);
        using JsonDocument response = JsonDocument.Parse(raw);
        JsonElement root = response.RootElement;
        JsonElement choice = root.GetProperty("choices")[0];
        JsonElement message = choice.GetProperty("message");
        JsonElement contentResult = message.GetProperty("content");
        string answer = contentResult.ValueKind switch
        {
            JsonValueKind.String => contentResult.GetString() ?? "",
            JsonValueKind.Array => string.Join("\n", contentResult.EnumerateArray()
                .Where(x => x.TryGetProperty("text", out var txt) && txt.ValueKind == JsonValueKind.String)
                .Select(x => x.GetProperty("text").GetString() ?? "")),
            _ => ""
        };
        if (string.IsNullOrWhiteSpace(answer)) throw new InvalidOperationException(
            "The model returned no text. Check the local model and the server logs.");
        if (onTextDelta is not null) await onTextDelta(answer); // non-streaming fallback for providers without SSE
        return answer.Trim();
    }

    // Tool calls are accepted only inside explicit tool-authorized chat-agent execution.
    // Ghost uses llama.cpp's OpenAI-compatible function calling (--jinja is normally required).
    public async Task<RelayAgentStep> CompleteAgentStepAsync(string provider,
        IReadOnlyList<object> turns, string instructions, CancellationToken cancellationToken)
    {
        if (provider is not ("api" or "ghost"))
            throw new NotSupportedException("Agent tools require an API-compatible model or OAuth.");
        if (provider == "api" && !Configured)
            throw new InvalidOperationException("API provider is not configured.");
        string url = provider == "ghost" ? _ghostUrl : _apiUrl;
        if (!UriValid(url))
            throw new InvalidOperationException("Provider URL must use HTTPS or loopback HTTP.");
        var messages = new List<object> { new { role = "system", content = instructions } };
        // For small local models, retain the request and a bounded suffix of COMPLETE
        // assistant-tool exchange groups. Do not send orphan tool messages.
        messages.AddRange(provider == "ghost" ? CompactGhostToolTurns(turns) : turns);
        var payload = new Dictionary<string, object?>
        {
            ["model"] = Model(provider),
            ["messages"] = messages,
            ["tools"] = RelayAgentTools.ChatCompletions(),
            ["tool_choice"] = "auto",
            ["parallel_tool_calls"] = false,
            ["stream"] = false
        };
        if (provider == "api" && !GhostLocal.Matches(url)) ReasoningSettings.ApplyToChat(payload, _reasoning);
        else payload["max_tokens"] = GhostAgentOutputLimit();
        string raw = await PostAsync(url, payload, provider, cancellationToken);
        using JsonDocument json = JsonDocument.Parse(raw);
        JsonElement assistant = json.RootElement.GetProperty("choices")[0].GetProperty("message");
        string text = assistant.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String
            ? content.GetString() ?? "" : "";
        var calls = new List<RelayAgentToolCall>();
        if (assistant.TryGetProperty("tool_calls", out var nodes) && nodes.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement call in nodes.EnumerateArray())
            {
                if (!call.TryGetProperty("function", out var fn)) continue;
                string id = call.TryGetProperty("id", out var callId) ? callId.GetString() ?? "" : "";
                string name = fn.TryGetProperty("name", out var funcName) ? funcName.GetString() ?? "" : "";
                string arguments = fn.TryGetProperty("arguments", out var parameters) &&
                    parameters.ValueKind == JsonValueKind.String ? parameters.GetString() ?? "{}" : "{}";
                if (!string.IsNullOrWhiteSpace(id)) calls.Add(new(id, name, arguments));
            }
        }
        JsonElement firstChoice = json.RootElement.GetProperty("choices")[0];
        bool incomplete = firstChoice.TryGetProperty("finish_reason", out var endReason) &&
            endReason.ValueKind == JsonValueKind.String && endReason.GetString() == "length";
        return new RelayAgentStep(text, calls, new object[] { assistant.Clone() }, incomplete);
    }

    private static int GhostAgentOutputLimit() =>
        int.TryParse(Environment.GetEnvironmentVariable("NATIVO_GHOST_AGENT_MAX_OUTPUT_TOKENS"), out int value)
            ? Math.Clamp(value, 256, 2048) : 768;

    private static IReadOnlyList<object> CompactGhostToolTurns(IReadOnlyList<object> turns)
    {
        // Anchor the CURRENT task, not an older conversation message.
        // Preserve only completed assistant-tool exchanges after that task.
        int anchorIndex = -1;
        for (int i = 0; i < turns.Count; i++)
        {
            using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(turns[i]));
            JsonElement root = doc.RootElement;
            if (root.TryGetProperty("role", out var role) && role.ValueKind == JsonValueKind.String &&
                role.GetString() == "user") anchorIndex = i;
        }
        if (anchorIndex < 0) return turns.TakeLast(2).ToArray();
        var groups = new List<List<object>>();
        List<object>? current = null;
        foreach (object item in turns.Skip(anchorIndex + 1))
        {
            using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(item));
            JsonElement root = doc.RootElement;
            string role = root.TryGetProperty("role", out var node) && node.ValueKind == JsonValueKind.String
                ? node.GetString() ?? "" : "";
            if (role == "assistant")
            {
                current = new List<object>();
                groups.Add(current);
            }
            if (current is not null) current.Add(item);
        }
        var output = new List<object> { turns[anchorIndex] };
        // Leave space for schemas, system instructions and generation on an 8K context.
        int limit = int.TryParse(Environment.GetEnvironmentVariable("NATIVO_GHOST_AGENT_HISTORY_CHARS"), out int parsed)
            ? Math.Clamp(parsed, 1500, 16000) : 7000;
        int used = JsonSerializer.Serialize(turns[anchorIndex]).Length;
        var kept = new List<List<object>>();
        foreach (var group in groups.AsEnumerable().Reverse())
        {
            int size = group.Sum(i => JsonSerializer.Serialize(i).Length);
            if (used + size > limit) continue;
            kept.Add(group);
            used += size;
        }
        foreach (var group in kept.AsEnumerable().Reverse()) output.AddRange(group);
        return output;
    }

    private async Task<string> StreamGhostAsync(string url, Dictionary<string, object?> payload,
        Func<string, Task> onTextDelta, CancellationToken cancellationToken)
    {
        GhostLocal.Prepare(url, payload);
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(payload) };
        if (GhostLocal.Key(url, null) is { } key) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Ghost HTTP {(int)response.StatusCode}; review local model settings.",
                null, response.StatusCode);

        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(responseStream, Encoding.UTF8);
        var output = new StringBuilder();
        bool finished = false;
        bool outputLimitReached = false;
        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            string data = line[5..].Trim();
            if (data == "[DONE]") { finished = true; break; }
            if (data.Length == 0) continue;
            using JsonDocument evt = JsonDocument.Parse(data);
            JsonElement root = evt.RootElement;
            if (root.TryGetProperty("error", out _))
                throw new InvalidOperationException("Ghost reported a stream error. Check the local llama.cpp logs.");
            if (!root.TryGetProperty("choices", out var choices) ||
                choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                continue;
            JsonElement choice = choices[0];
            if (choice.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String)
            {
                finished = true;
                outputLimitReached = reason.GetString() == "length";
            }
            if (!choice.TryGetProperty("delta", out var delta) ||
                !delta.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String)
                continue;
            string chunk = content.GetString() ?? "";
            if (chunk.Length == 0) continue;
            output.Append(chunk);
            await onTextDelta(chunk);
        }
        if (output.Length == 0)
            throw new InvalidOperationException("Ghost generated no visible text. Try a higher output token limit or check the model template.");
        if (!finished)
            throw new IOException("Ghost stream disconnected before completion; partial text was received.");
        if (outputLimitReached)
        {
            const string notice = "\n\n[Ghost reached its output token limit. Ask to continue if needed.]";
            output.Append(notice);
            await onTextDelta(notice);
        }
        return output.ToString().Trim();
    }

    private async Task<string> PostAsync(string url, Dictionary<string, object?> payload,
        string provider, CancellationToken cancellationToken)
    {
        GhostLocal.Prepare(url, payload);
        async Task<HttpResponseMessage> SendAsync()
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(payload)
            };
            var key = GhostLocal.Key(url, provider == "api" ? _apiKey : null);
            if (!string.IsNullOrWhiteSpace(key))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            return await _http.SendAsync(req, cancellationToken);
        }
        using HttpResponseMessage response = await SendAsync();
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (provider == "api" && (int)response.StatusCode == 400 && payload.ContainsKey("reasoning_effort") &&
            ReasoningSettings.IsUnsupportedParameter(body, "reasoning_effort"))
        {
            // A non-standard compatible provider may not support effort. Retry once,
            // never transmit a chain-of-thought instruction in the prompt instead.
            payload.Remove("reasoning_effort");
            using HttpResponseMessage retry = await SendAsync();
            string retryBody = await retry.Content.ReadAsStringAsync(cancellationToken);
            if (!retry.IsSuccessStatusCode)
                throw new HttpRequestException($"API HTTP {(int)retry.StatusCode}; review provider settings.", null, retry.StatusCode);
            return retryBody;
        }
        if (!response.IsSuccessStatusCode)
        {
            if (provider == "ghost" && ((int)response.StatusCode is 400 or 422) &&
                (body.Contains("tools", StringComparison.OrdinalIgnoreCase) ||
                 body.Contains("template", StringComparison.OrdinalIgnoreCase) ||
                 body.Contains("jinja", StringComparison.OrdinalIgnoreCase)))
                throw new NotSupportedException("Ghost function calling was rejected. Restart llama-server with --jinja and a compatible tool-call template, then test /agent again.");
            throw new HttpRequestException($"{(provider == "ghost" ? "Ghost" : "API")} HTTP {(int)response.StatusCode}; review provider settings.", null, response.StatusCode);
        }
        return body;
    }

    private static bool UriValid(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);

    public void Dispose() => _http.Dispose();
}

