using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NativoAgent;

// OpenAI Sign in with ChatGPT for locally hosted open-source tools.
// Docs: https://developers.openai.com/siwc/token-sharing-open-source/sign-in
internal sealed class ChatGptAuth : IDisposable
{
    private const string Issuer = "https://auth.openai.com";
    private const string Resource = "https://api.openai.com/v1";
    private const string Scopes = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(40) };
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly string _root = Environment.GetEnvironmentVariable("NATIVO_AUTH_DIR") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NativoAgent");
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private AuthSession? _current;
    private string? _activePath;

    public ChatGptAuth() => LoadCurrent();
    public bool IsLoggedIn => _current?.AccessToken is { Length: > 0 } && _current.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("chatgpt.tokens.use.direct");
    public string AccountLabel => _current is null ? "not connected" :
        $"{(_current.Email ?? _current.Subject)} [ChatGPT plan: {(IsLoggedIn ? "authorized" : "not authorized")}]";

    public async Task LoginAsync(bool createNew, bool headless = false)
    {
        Directory.CreateDirectory(_root);
        SecureDirectory(_root);
        string hostId = GetOrCreateHostId();
        AuthSession? target = createNew ? null : _current;
        string clientId = target?.ClientId ?? "dynamic_agent_client";
        string nonce = RandomUrlToken();
        string state = RandomUrlToken();
        string verifier = RandomUrlToken();
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        // On headless hosts a predictable loopback port makes SSH -L forwarding possible.
        // Allow an explicit override for hosts with another service on port 1455.
        string? configuredPort = Environment.GetEnvironmentVariable("NATIVO_AUTH_PORT");
        int listenPort = headless ? 1455 : 0;
        if (!string.IsNullOrWhiteSpace(configuredPort))
        {
            if (!int.TryParse(configuredPort, out listenPort) || listenPort < 1024 || listenPort > 65535)
                throw new InvalidOperationException("NATIVO_AUTH_PORT deve estar entre 1024 e 65535.");
        }
        var listener = new TcpListener(IPAddress.Loopback, listenPort);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string redirect = $"http://127.0.0.1:{port}/auth/callback";
        var parameters = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["ext_agent_host_id"] = hostId,
            ["response_type"] = "code",
            ["redirect_uri"] = redirect,
            ["scope"] = Scopes,
            ["resource"] = Resource,
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = challenge
        };
        if (target is null) parameters["agent_name_hint"] = "NativoAgent.NET";
        string url = $"{Issuer}/api/accounts/authorize?{FormQuery(parameters)}";
        // Print the URL even if launching xdg-open returns success without an actual GUI.
        // The URL is for this sign-in attempt only; never post it publicly.
        Console.WriteLine($"Callback OAuth local: {redirect}");
        Console.WriteLine($"Authorization URL (open it in a browser while keeping your SSH tunnel active):\n{url}");
        if (!headless)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Console.WriteLine($"Browser did not open automatically ({ex.Message}). Use the link shown above.");
            }
        }
        else
            Console.WriteLine("Headless mode: no browser is started on this machine. Use trusted SSH -L port forwarding from your client.");

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(headless ? 10 : 5));
        Dictionary<string, string> callback;
        try { callback = await ReadCallbackAsync(listener, timeout.Token); }
        finally { listener.Stop(); }
        if (!callback.TryGetValue("state", out string? receivedState) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(receivedState), Encoding.UTF8.GetBytes(state)))
            throw new InvalidOperationException("Invalid OAuth state; sign-in aborted.");
        if (callback.TryGetValue("error", out string? error))
            throw new InvalidOperationException($"Authorization denied: {error}.");
        if (!callback.TryGetValue("code", out string? code) || string.IsNullOrWhiteSpace(code))
            throw new InvalidOperationException("No authorization code was returned by the browser.");
        if (target is null)
        {
            if (!callback.TryGetValue("client_id", out string? issued) || string.IsNullOrWhiteSpace(issued) || issued == "dynamic_agent_client")
                throw new InvalidOperationException("Registration incomplete: issued client_id was not returned.");
            clientId = issued;
        }
        else if (callback.TryGetValue("client_id", out string? returned) && returned != clientId)
            throw new InvalidOperationException("Returned client_id does not match the selected account.");

        using JsonDocument tokens = await RequestTokensAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["client_id"] = clientId,
            ["code"] = code, ["code_verifier"] = verifier,
            ["redirect_uri"] = redirect, ["resource"] = Resource
        });
        JsonElement fields = tokens.RootElement;
        string idToken = Required(fields, "id_token");
        string subject = await ValidateIdTokenAsync(idToken, clientId, nonce);
        if (target?.Subject is { Length: > 0 } oldSubject && oldSubject != subject)
            throw new InvalidOperationException("The authenticated account differs from the account already registered.");
        var profile = new AuthSession
        {
            ClientId = clientId, HostId = hostId, Subject = subject,
            Email = DecodeClaim(idToken, "email"),
            IdToken = idToken,
            AccessToken = Required(fields, "access_token"),
            RefreshToken = Required(fields, "refresh_token"),
            Scopes = Required(fields, "scope"),
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(fields.GetProperty("expires_in").GetInt32())
        };
        string path = Path.Combine(_root, "profiles", $"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clientId)))}.json");
        SaveProfile(path, profile);
        SaveProtected(Path.Combine(_root, "active.txt"), clientId);
        _current = profile;
        _activePath = path;
        Console.WriteLine($"Conta conectada: {AccountLabel}");
        if (!IsLoggedIn)
            Console.WriteLine("Sign-in succeeded, but direct ChatGPT plan usage was not authorized. Check eligibility and run /login again.");
    }

    public async Task<string> AccessTokenAsync()
    {
        if (_current is null || !IsLoggedIn)
            throw new InvalidOperationException("Use /login e autorize o uso do plano ChatGPT.");
        await _refreshLock.WaitAsync();
        try
        {
            if (_current.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2)) return _current.AccessToken;
            if (string.IsNullOrWhiteSpace(_current.RefreshToken)) throw new InvalidOperationException("Session expired. Run /login.");
            using JsonDocument tokens = await RequestTokensAsync(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["client_id"] = _current.ClientId,
                ["refresh_token"] = _current.RefreshToken, ["resource"] = Resource
            });
            var fields = tokens.RootElement;
            // Read all values first, then replace the rotating credentials together.
            string newAccessToken = Required(fields, "access_token");
            string newRefreshToken = Required(fields, "refresh_token");
            string newScopes = fields.TryGetProperty("scope", out var scope) && scope.ValueKind == JsonValueKind.String
                ? scope.GetString() ?? _current.Scopes : _current.Scopes;
            DateTimeOffset newExpiry = DateTimeOffset.UtcNow.AddSeconds(fields.GetProperty("expires_in").GetInt32());
            if (_activePath is null) throw new InvalidOperationException("Local do perfil desconhecido.");
            _current.AccessToken = newAccessToken;
            _current.RefreshToken = newRefreshToken;
            _current.Scopes = newScopes;
            _current.ExpiresAt = newExpiry;
            SaveProfile(_activePath, _current);
            if (!IsLoggedIn) throw new InvalidOperationException("ChatGPT plan permission is no longer available. Run /login.");
            return _current.AccessToken;
        }
        finally { _refreshLock.Release(); }
    }

    public async Task LogoutAsync()
    {
        if (_current is null) { Console.WriteLine("No active account."); return; }
        bool revoked = false;
        if (!string.IsNullOrWhiteSpace(_current.RefreshToken))
        {
            try
            {
                using JsonDocument config = await _http.GetFromJsonDocumentAsync($"{Issuer}/.well-known/openid-configuration");
                string endpoint = Required(config.RootElement, "revocation_endpoint");
                using var response = await _http.PostAsync(endpoint, new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["token"] = _current.RefreshToken,
                    ["token_type_hint"] = "refresh_token",
                    ["client_id"] = _current.ClientId
                }));
                revoked = response.IsSuccessStatusCode;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            { /* Inform below; do not retain local credentials. */ }
        }
        _current.AccessToken = "";
        _current.RefreshToken = "";
        _current.IdToken = "";
        _current.ExpiresAt = DateTimeOffset.MinValue;
        if (_activePath is not null) SaveProfile(_activePath, _current);
        Console.WriteLine(revoked ? "Session revoked and local sign-in cleared." :
            "Local sign-in cleared; remote revocation could not be confirmed. Review connected apps in ChatGPT settings.");
    }

    public async Task<List<(string Id, string Name)>> ModelsAsync()
    {
        string token = await AccessTokenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Resource}/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request);
        string payload = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"Model catalog HTTP {(int)response.StatusCode}; verify access permissions.");
        using JsonDocument doc = JsonDocument.Parse(payload);
        JsonElement arr = doc.RootElement.TryGetProperty("models", out var models) ? models : doc.RootElement.GetProperty("data");
        var result = new List<(string, string)>();
        foreach (JsonElement model in arr.EnumerateArray())
        {
            if (model.TryGetProperty("visibility", out var visibility) && visibility.GetString() != "list") continue;
            string id = model.TryGetProperty("slug", out var slug) ? slug.GetString() ?? "" : model.GetProperty("id").GetString() ?? "";
            string name = model.TryGetProperty("display_name", out var label) ? label.GetString() ?? id : id;
            if (id.Length > 0) result.Add((id, name));
        }
        return result;
    }

    private void LoadCurrent()
    {
        try
        {
            string active = Path.Combine(_root, "active.txt");
            if (!File.Exists(active)) return;
            string clientId = File.ReadAllText(active).Trim();
            string path = Path.Combine(_root, "profiles", $"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(clientId)))}.json");
            if (!File.Exists(path)) return;
            _current = JsonSerializer.Deserialize<AuthSession>(File.ReadAllText(path), _json);
            if (_current?.ClientId == clientId) _activePath = path;
            else _current = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Console.Error.WriteLine($"Warning: local credentials could not be loaded ({ex.GetType().Name})."); }
    }

    private string GetOrCreateHostId()
    {
        string path = Path.Combine(_root, "host-id.txt");
        if (File.Exists(path)) return File.ReadAllText(path).Trim();
        string id = $"urn:uuid:{Guid.NewGuid()}";
        SaveProtected(path, id);
        return id;
    }

    private void SaveProfile(string path, AuthSession profile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SecureDirectory(Path.GetDirectoryName(path)!);
        SaveProtected(path, JsonSerializer.Serialize(profile, _json));
    }

    private static void SecureDirectory(string directory)
    {
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static void SaveProtected(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                byte[] bytes = Encoding.UTF8.GetBytes(content);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private async Task<JsonDocument> RequestTokensAsync(Dictionary<string, string> fields)
    {
        using var response = await _http.PostAsync($"{Issuer}/api/accounts/oauth/token", new FormUrlEncodedContent(fields));
        string body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"OAuth HTTP {(int)response.StatusCode}; check account permissions or sign in again.");
        return JsonDocument.Parse(body);
    }

    private async Task<string> ValidateIdTokenAsync(string jwt, string clientId, string nonce)
    {
        string[] parts = jwt.Split('.');
        if (parts.Length != 3) throw new InvalidOperationException("Invalid ID token.");
        using JsonDocument header = JsonDocument.Parse(Base64UrlDecode(parts[0]));
        using JsonDocument claims = JsonDocument.Parse(Base64UrlDecode(parts[1]));
        if (Required(header.RootElement, "alg") != "RS256") throw new InvalidOperationException("Unsupported ID-token signature algorithm.");
        string kid = Required(header.RootElement, "kid");
        using JsonDocument discovery = await _http.GetFromJsonDocumentAsync($"{Issuer}/.well-known/openid-configuration");
        string jwksUrl = Required(discovery.RootElement, "jwks_uri");
        if (!Uri.TryCreate(jwksUrl, UriKind.Absolute, out var jwksUri) || jwksUri.Scheme != Uri.UriSchemeHttps || jwksUri.Host != "auth.openai.com")
            throw new InvalidOperationException("Unexpected OpenAI JWKS endpoint.");
        using JsonDocument keys = await _http.GetFromJsonDocumentAsync(jwksUrl);
        JsonElement key = keys.RootElement.GetProperty("keys").EnumerateArray()
            .FirstOrDefault(k => k.TryGetProperty("kid", out var value) && value.GetString() == kid &&
                                 k.TryGetProperty("kty", out var type) && type.GetString() == "RSA");
        if (key.ValueKind == JsonValueKind.Undefined) throw new InvalidOperationException("ID-token public key not found.");
        var rsaParams = new RSAParameters
        {
            Modulus = Base64UrlDecode(Required(key, "n")), Exponent = Base64UrlDecode(Required(key, "e"))
        };
        using RSA rsa = RSA.Create();
        rsa.ImportParameters(rsaParams);
        bool valid = rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Base64UrlDecode(parts[2]),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        if (!valid) throw new InvalidOperationException("Invalid ID-token signature.");
        JsonElement payload = claims.RootElement;
        if (Required(payload, "iss") != Issuer || Required(payload, "nonce") != nonce)
            throw new InvalidOperationException("Invalid ID-token issuer or nonce.");
        JsonElement audience = payload.GetProperty("aud");
        bool audienceMatches = audience.ValueKind == JsonValueKind.String ? audience.GetString() == clientId :
            audience.ValueKind == JsonValueKind.Array && audience.EnumerateArray().Any(v => v.GetString() == clientId);
        if (!audienceMatches) throw new InvalidOperationException("Invalid ID-token audience.");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (payload.GetProperty("exp").GetInt64() < now ||
            (payload.TryGetProperty("nbf", out var nbf) && nbf.GetInt64() > now + 60))
            throw new InvalidOperationException("ID token expired or not yet valid.");
        return Required(payload, "sub");
    }

    private static async Task<Dictionary<string, string>> ReadCallbackAsync(TcpListener listener, CancellationToken cancellation)
    {
        using TcpClient client = await listener.AcceptTcpClientAsync(cancellation);
        using NetworkStream network = client.GetStream();
        using var reader = new StreamReader(network, Encoding.ASCII, false, 4096, leaveOpen: true);
        string? request = await reader.ReadLineAsync(cancellation);
        if (request is null || request.Length > 8192 || !request.StartsWith("GET /auth/callback?", StringComparison.Ordinal))
            throw new InvalidOperationException("Callback OAuth inesperado.");
        // Drain the request headers, limiting request size. This listener binds only to loopback.
        for (int i = 0; i < 60; i++)
        {
            string? line = await reader.ReadLineAsync(cancellation);
            if (line is null || line.Length == 0) break;
            if (line.Length > 8192) throw new InvalidOperationException("HTTP header too large.");
        }
        var query = new Uri("http://127.0.0.1" + request.Split(' ')[1]).Query;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string item in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] pair = item.Split('=', 2);
            values[Uri.UnescapeDataString(pair[0])] = Uri.UnescapeDataString(pair.Length > 1 ? pair[1].Replace('+', ' ') : "");
        }
        string html = "<!doctype html><html lang='en'><meta charset='utf-8'><title>NativoAgent.NET</title><body><h2>Authorization callback received by NativoAgent.NET</h2><p>Return to your terminal to check the result. You may close this window.</p></body></html>";
        byte[] bytes = Encoding.UTF8.GetBytes(html);
        string headers = $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n";
        await network.WriteAsync(Encoding.ASCII.GetBytes(headers), cancellation);
        await network.WriteAsync(bytes, cancellation);
        return values;
    }

    private static string FormQuery(Dictionary<string, string> values) => string.Join('&', values.Select(v => $"{Uri.EscapeDataString(v.Key)}={Uri.EscapeDataString(v.Value)}"));
    private static string RandomUrlToken() => Base64Url(RandomNumberGenerator.GetBytes(32));
    private static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] Base64UrlDecode(string value)
    {
        string standard = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(standard.PadRight((standard.Length + 3) / 4 * 4, '='));
    }
    private static string Required(JsonElement obj, string key) => obj.GetProperty(key).GetString() ?? throw new InvalidOperationException($"Campo ausente: {key}");
    private static string? DecodeClaim(string jwt, string claim)
    {
        using JsonDocument payload = JsonDocument.Parse(Base64UrlDecode(jwt.Split('.')[1]));
        return payload.RootElement.TryGetProperty(claim, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
    public void Dispose() { _http.Dispose(); _refreshLock.Dispose(); }

    private sealed class AuthSession
    {
        public string ClientId { get; set; } = "";
        public string HostId { get; set; } = "";
        public string Subject { get; set; } = "";
        public string? Email { get; set; }
        public string IdToken { get; set; } = "";
        public string AccessToken { get; set; } = "";
        public string RefreshToken { get; set; } = "";
        public string Scopes { get; set; } = "";
        public DateTimeOffset ExpiresAt { get; set; }
    }
}

internal static class JsonHttpExtensions
{
    public static async Task<JsonDocument> GetFromJsonDocumentAsync(this HttpClient http, string url)
    {
        using var response = await http.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}
