using System.Text;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace NativoAgent.Mobile;

internal sealed class RelayClient
{
    private HttpClient? _http;
    public void Configure(string url, string token)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)))
            throw new ArgumentException("Use a private HTTPS URL (HTTP is only allowed for localhost).");
        if (token.Trim().Length < 32) throw new ArgumentException("Invalid operator token.");
        _http?.Dispose();
        _http = new HttpClient { BaseAddress = uri, Timeout = TimeSpan.FromMinutes(15) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
    }
    private HttpClient Client => _http ?? throw new InvalidOperationException("Connect first.");
    public async Task<JsonDocument> GetAsync(string path, CancellationToken cancellationToken = default)
    {
        using var response = await Client.GetAsync(path, cancellationToken);
        await CheckAsync(response);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
    }
    public async Task<JsonDocument> PostAsync(string path, object body)
    {
        using var response = await Client.PostAsJsonAsync(path, body);
        await CheckAsync(response);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
    public async Task<JsonDocument> UploadAsync(string name, Stream stream)
    {
        using var form = new MultipartFormDataContent();
        using var part = new StreamContent(stream);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(part, "file", name);
        using var response = await Client.PostAsync("api/attachments", form);
        await CheckAsync(response);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
    public async Task<string> StreamChatAsync(string sessionId, string message, string? attachmentId,
        Action<string> onDelta, CancellationToken cancellationToken = default,
        Action<string>? onStatus = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"api/chat/sessions/{sessionId}/stream")
        {
            Content = JsonContent.Create(new { message, attachmentId })
        };
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await CheckAsync(response);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var accumulated = new StringBuilder();
        string? kind = null;
        string? data = null;
        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal)) { kind = line[7..].Trim(); continue; }
            if (line.StartsWith("data: ", StringComparison.Ordinal)) { data = line[6..]; continue; }
            if (line.Length != 0 || kind is null || data is null) continue;
            using var packet = JsonDocument.Parse(data);
            if (kind == "delta")
            {
                string chunk = packet.RootElement.GetProperty("text").GetString() ?? "";
                accumulated.Append(chunk);
                onDelta(accumulated.ToString());
            }
            else if (kind == "status" && packet.RootElement.TryGetProperty("message", out var status))
                onStatus?.Invoke(status.GetString() ?? "Working...");
            else if (kind == "done") return packet.RootElement.GetProperty("reply").GetString() ?? "";
            else if (kind == "error") throw new InvalidOperationException(packet.RootElement.GetProperty("message").GetString());
            kind = null;
            data = null;
        }
        throw new IOException("The stream ended before the response was complete.");
    }

    private static async Task CheckAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            if ((int)response.StatusCode is 401 or 403)
                throw new HttpRequestException("Relay access denied. Check the phone token in connection settings.", null, response.StatusCode);
            string message = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"HTTP {(int)response.StatusCode}: {message[..Math.Min(250, message.Length)]}");
        }
    }
}
