namespace NativoAgent;

internal static class GhostLocal
{
    public static bool Matches(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u)
        && u.Scheme == "http" && u.Host == "127.0.0.1" && u.Port == 18792
        && u.UserInfo.Length == 0 && u.PathAndQuery == "/v1/chat/completions";

    public static string? Key(string url, string? fallback)
    {
        if (!Matches(url)) return fallback;
        var file = Environment.GetEnvironmentVariable("NATIVO_GHOST_KEY_FILE");
        if (string.IsNullOrWhiteSpace(file))
        {
            file = @"D:\GhostJI\engine.key";
            if (!OperatingSystem.IsWindows() || !File.Exists(file)) return fallback;
        }
        var key = File.ReadAllText(file).Trim();
        if (key.Length == 0) throw new InvalidOperationException("GhostJI: empty local key file.");
        return key;
    }

    public static void Prepare(string url, Dictionary<string, object?> payload)
    {
        if (!Matches(url)) return;
        payload["chat_template_kwargs"] = new { enable_thinking = false };
        payload.TryAdd("max_tokens", 2048);
    }
}
