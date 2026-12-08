using System.Text.Json;
using System.Text.RegularExpressions;

internal sealed record UploadItem(string Id, string FileName, string MediaType, string Extension, long Size, DateTimeOffset CreatedUtc);

internal sealed class RelayUploads
{
    private const long Limit = 50L * 1024 * 1024;
    private const long TotalLimit = 1024L * 1024 * 1024;
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    { ".png", ".jpg", ".jpeg", ".webp", ".pdf", ".txt", ".md", ".csv", ".json", ".cs", ".csproj", ".xaml", ".js", ".ts", ".tsx", ".jsx", ".py", ".html", ".css", ".xml", ".yaml", ".yml", ".sql", ".log", ".mp4", ".webm", ".mov" };
    private readonly string _folder;
    private readonly object _guard = new();
    public RelayUploads()
    {
        _folder = Environment.GetEnvironmentVariable("NATIVO_RELAY_UPLOAD_DIR") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "nativorelay", "attachments");
        Directory.CreateDirectory(_folder);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public IReadOnlyList<UploadItem> List() => Directory.EnumerateFiles(_folder, "*.json")
        .OrderByDescending(File.GetCreationTimeUtc).Take(100)
        .Select(f => Read(f)).Where(item => item is not null).Cast<UploadItem>().ToArray();

    public UploadItem? Find(string id)
    {
        if (!Regex.IsMatch(id, "^[a-f0-9]{32}$", RegexOptions.CultureInvariant)) return null;
        return Read(Path.Combine(_folder, id + ".json"));
    }

    public string FilePath(UploadItem item) => Path.Combine(_folder, item.Id + item.Extension);

    public bool Delete(string id)
    {
        lock (_guard)
        {
            var item = Find(id);
            if (item is null) return false;
            File.Delete(FilePath(item));
            File.Delete(Path.Combine(_folder, id + ".json"));
            return true;
        }
    }

    public async Task<UploadItem> SaveAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length is < 1 or > Limit) throw new InvalidDataException("Maximum attachment size is 50 MiB.");
        string name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(name)) name = "anexo";
        name = name[..Math.Min(name.Length, 120)];
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (!Extensions.Contains(extension)) throw new InvalidDataException("File extension is not accepted for inspection.");
        // Avoid unbounded disk growth and skip symlinked upload paths.
        lock (_guard)
        {
            long current = Directory.EnumerateFiles(_folder).Where(f => !f.EndsWith(".json", StringComparison.Ordinal))
                .Sum(f => new FileInfo(f).Length);
            if (current + file.Length > TotalLimit) throw new InvalidDataException("Inbox reached 1 GiB. Delete old attachments before uploading more.");
        }
        string id = Guid.NewGuid().ToString("N");
        string destination = Path.Combine(_folder, id + extension);
        try
        {
            await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
                await file.CopyToAsync(output, ct);
            var item = new UploadItem(id, name, file.ContentType[..Math.Min(file.ContentType.Length, 100)], extension,
                new FileInfo(destination).Length, DateTimeOffset.UtcNow);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(destination, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            string meta = Path.Combine(_folder, id + ".json");
            await File.WriteAllTextAsync(meta, JsonSerializer.Serialize(item), ct);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(meta, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return item;
        }
        catch { if (File.Exists(destination)) File.Delete(destination); throw; }
    }

    private static UploadItem? Read(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<UploadItem>(File.ReadAllText(file)) : null; }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
    }
}
