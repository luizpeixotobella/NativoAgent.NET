using Microsoft.Playwright;

namespace NativoAgent.Browser;

/// <summary>
/// Local managed Chromium profile. Not connected to the user's regular Chrome profile.
/// No host OS sandbox is added by NativoAgent (Chromium may retain its own protections).
/// Not thread-safe; callers must serialize commands.
/// </summary>
public sealed class BrowserAgent : IAsyncDisposable
{
    private readonly string _profileDirectory;
    private readonly bool _headless;
    private readonly string? _channel;
    private IPlaywright? _playwright;
    private IBrowserContext? _context;
    private IPage? _page;

    public BrowserAgent(string? profileDirectory = null, bool? headless = null)
    {
        _profileDirectory = profileDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nativoagent", "browser-profile");
        _headless = headless ?? (Environment.GetEnvironmentVariable("NATIVO_BROWSER_HEADLESS") == "1");
        string? channel = Environment.GetEnvironmentVariable("NATIVO_BROWSER_CHANNEL")?.ToLowerInvariant();
        _channel = channel is "chrome" or "msedge" ? channel : null;
    }

    public string Status => _page is null ? "Browser closed." : $"Navegador aberto: {_page.Url}";

    private async Task<IPage> PageAsync()
    {
        if (_page is not null && !_page.IsClosed) return _page;
        _playwright ??= await Playwright.CreateAsync();
        Directory.CreateDirectory(_profileDirectory);
        _context = await _playwright.Chromium.LaunchPersistentContextAsync(
            _profileDirectory,
            new BrowserTypeLaunchPersistentContextOptions
            {
                Headless = _headless,
                Channel = _channel,
                AcceptDownloads = false
            });
        _page = _context.Pages.FirstOrDefault(p => !p.IsClosed) ?? await _context.NewPageAsync();
        _page.SetDefaultTimeout(15000);
        return _page;
    }

    private static string UrlFromInput(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") || string.IsNullOrEmpty(uri.Host))
            throw new ArgumentException("Use uma URL absoluta http:// ou https://.");
        return uri.ToString();
    }

    public async Task<string> OpenAsync(string url)
    {
        IPage page = await PageAsync();
        await page.GotoAsync(UrlFromInput(url), new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 30000 });
        return $"Page: {await page.TitleAsync()}\nURL: {page.Url}";
    }

    public async Task<string> ReadAsync(int maxCharacters = 7000)
    {
        IPage page = await PageAsync();
        string body = await page.Locator("body").InnerTextAsync();
        if (body.Length > maxCharacters) body = body[..maxCharacters] + "\n[text truncated]";
        return $"Title: {await page.TitleAsync()}\nURL: {page.Url}\n\n{body}";
    }

    public async Task<string> ClickAsync(string selector)
    {
        IPage page = await PageAsync();
        await page.Locator(selector).ClickAsync();
        return $"Clicked {selector}; current page: {page.Url}";
    }

    public async Task<string> FillAsync(string selector, string value)
    {
        IPage page = await PageAsync();
        await page.Locator(selector).FillAsync(value);
        return $"Field {selector} filled (value omitted from report).";
    }

    public async Task<string> ScreenshotAsync(string path)
    {
        IPage page = await PageAsync();
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = path, FullPage = false });
        return $"Screenshot: {path}";
    }

    public async Task<string> ScreenshotBase64Async()
    {
        IPage page = await PageAsync();
        byte[] bytes = await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Type = ScreenshotType.Jpeg,
            Quality = 60,
            FullPage = false
        });
        if (bytes.Length > 1_000_000) throw new InvalidOperationException("Screenshot excede 1 MB.");
        return Convert.ToBase64String(bytes);
    }

    public async Task CloseAsync()
    {
        if (_context is not null) await _context.CloseAsync();
        _context = null;
        _page = null;
        _playwright?.Dispose();
        _playwright = null;
    }

    public async ValueTask DisposeAsync() => await CloseAsync();
}
