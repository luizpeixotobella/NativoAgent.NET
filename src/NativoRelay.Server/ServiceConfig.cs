using System.Text;

internal static class ServiceConfig
{
    public static void Load()
    {
        string defaultPath = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "NativoAgent", "service.env")
            : "/etc/nativoagent/service.env";
        string path = Environment.GetEnvironmentVariable("NATIVO_CONFIG_FILE") ?? defaultPath;
        if (!File.Exists(path)) return;
        // Values are literal (no shell eval/interpolation), and launch environment wins.
        foreach (string original in File.ReadAllLines(path, Encoding.UTF8))
        {
            string line = original.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            int equal = line.IndexOf('=');
            if (equal <= 0) continue;
            string key = line[..equal].Trim();
            if (!key.StartsWith("NATIVO_", StringComparison.Ordinal) && key != "ASPNETCORE_ENVIRONMENT")
                continue;
            if (Environment.GetEnvironmentVariable(key) is null)
                Environment.SetEnvironmentVariable(key, line[(equal + 1)..]);
        }
    }
}
