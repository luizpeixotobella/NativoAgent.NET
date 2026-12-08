// Installs the Chromium browser used by NativoAgent.Browser.
// Must be run by the SAME desktop user who runs NativoRelay.Worker.
return Microsoft.Playwright.Program.Main(new[] { "install", "chromium" });
