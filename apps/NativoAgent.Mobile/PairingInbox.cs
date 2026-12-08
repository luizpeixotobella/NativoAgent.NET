namespace NativoAgent.Mobile;

// Receives pairing configuration only from an explicit, authorized ADB launch.
// The mobile UI confirms before any value is persisted to SecureStorage.
internal static class PairingInbox
{
    private static readonly object Gate = new();
    private static (string Url, string Token)? _pending;
    public static event Action? PairingArrived;

    public static void Offer(string url, string token)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) ||
            token.Length < 32 || token.Length > 512)
        {
            return;
        }
        lock (Gate) _pending = (url.Trim(), token.Trim());
        PairingArrived?.Invoke();
    }

    public static (string Url, string Token)? Take()
    {
        lock (Gate)
        {
            var pending = _pending;
            _pending = null;
            return pending;
        }
    }
}
