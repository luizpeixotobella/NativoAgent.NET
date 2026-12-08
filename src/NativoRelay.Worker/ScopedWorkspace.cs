using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// Scoped project operations. This is path confinement for direct file operations, NOT a sandbox:
/// approved build systems may execute arbitrary project code as the Worker account.
/// </summary>
internal static class ScopedWorkspace
{
    // Text detection is content-based, not a list of programming-language suffixes.
    // Do not overwrite binary or executable artefacts with a text-only editor.
    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    { ".exe", ".dll", ".so", ".dylib", ".obj", ".o", ".a", ".bin", ".elf", ".iso", ".zip", ".png", ".jpg", ".pdf" };
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly HashSet<string> ForbiddenSegments = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".ssh", ".aws", ".config", ".gnupg", "credentials", "secrets", "private", "node_modules",
        ".venv", ".nativoagent", ".env", ".npmrc", ".pypirc", "id_rsa", "id_ed25519", "engine.key"
    };

    public static async Task<string> ExecuteAsync(string action, JsonElement args, string configuredRoot,
        Func<string, CancellationToken, Task<bool>> approve, CancellationToken ct, string? backupDirectory = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(configuredRoot) || !Directory.Exists(configuredRoot))
                return "[denied] NATIVO_AGENT_PROJECT_ROOT is not configured as an existing folder on this Worker.";
            string root = Path.GetFullPath(configuredRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(root)) return "[denied] Invalid project root.";
            string path = ReadField(args, "path");
            string resolved = Resolve(root, path);
            switch (action)
            {
                case "workspace.list":
                    if (!Directory.Exists(resolved)) return "[error] Directory not found.";
                    string[] entries = Directory.EnumerateFileSystemEntries(resolved)
                        .Where(x => !ForbiddenSegments.Contains(Path.GetFileName(x)) &&
                            !Path.GetFileName(x).EndsWith(".key", StringComparison.OrdinalIgnoreCase) &&
                            !Path.GetFileName(x).Contains("token", StringComparison.OrdinalIgnoreCase) &&
                            !Path.GetFileName(x).Contains("credential", StringComparison.OrdinalIgnoreCase) &&
                            !Path.GetFileName(x).StartsWith(".env", StringComparison.OrdinalIgnoreCase))
                        .Take(150).Select(x => (Directory.Exists(x) ? "[dir] " : "[file] ") +
                            Path.GetRelativePath(root, x)).ToArray();
                    return entries.Length == 0 ? "(empty directory)" : string.Join("\n", entries);
                case "workspace.read":
                    if (!File.Exists(resolved)) return "[error] File not found.";
                    if (new FileInfo(resolved).Length > 96_000) return "[error] File too large (>96 KB). Read smaller files.";
                    string text = await File.ReadAllTextAsync(resolved, StrictUtf8, ct);
                    if (!IsText(text)) return "[error] File contains binary data; choose a text source file.";
                    if (Regex.IsMatch(text, @"-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----|\b(?:OPENAI_API_KEY|NATIVO_RELAY_PHONE_TOKEN|NATIVO_RELAY_WORKER_TOKEN)\s*[=:]", RegexOptions.IgnoreCase))
                        return "[denied] Potential credentials detected in source; content was not sent to the AI.";
                    return text.Length > 25_000 ? text[..25_000] + "\n[truncated: 25,000 characters]" : text;
                case "workspace.write":
                    string content = ReadField(args, "content");
                    if (content.Length > 55_000 || !IsText(content)) return "[error] Invalid or oversized text content.";
                    if (BinaryExtensions.Contains(Path.GetExtension(resolved))) return "[error] Binary/executable destination is not supported by the text editor.";
                    if (File.Exists(resolved) && !await ExistingFileIsTextAsync(resolved, ct)) return "[error] Refusing to overwrite an existing binary file with text.";
                    if (!await approve($"WRITE project source: {Path.GetRelativePath(root, resolved)} ({content.Length} chars)", ct))
                        return "[denied] Local write approval was not granted.";
                    Directory.CreateDirectory(Path.GetDirectoryName(resolved)!);
                    // Resolve a second time after directory creation to reject newly introduced junctions.
                    resolved = Resolve(root, path);
                    string? backup = null;
                    if (File.Exists(resolved))
                    {
                        string backupRoot = backupDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "NativoAgent", "project-backups");
                        Directory.CreateDirectory(backupRoot);
                        backup = Path.Combine(backupRoot, DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" +
                            Guid.NewGuid().ToString("N") + ".bak");
                        File.Copy(resolved, backup);
                    }
                    string temp = resolved + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        await File.WriteAllTextAsync(temp, content, new UTF8Encoding(false), ct);
                        File.Move(temp, resolved, true);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                    return "Wrote " + Path.GetRelativePath(root, resolved) +
                        (backup is null ? " (new file)." : " (previous version backed up outside project).");
                case "workspace.build":
                    if (!Directory.Exists(resolved)) return "[error] Build directory not found.";
                    string tool = ReadField(args, "tool");
                    if (!await approve($"RUN BUILD/TEST {tool} in {Path.GetRelativePath(root, resolved)}", ct))
                        return "[denied] Local build approval was not granted.";
                    return await BuildAsync(resolved, tool, ct);
                default: return "[denied] Unsupported workspace action.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or System.ComponentModel.Win32Exception or TimeoutException)
        { return "[error] " + ex.GetType().Name + ": " + ex.Message; }
    }

    private static string ReadField(JsonElement args, string field)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(field, out var value) ||
            value.ValueKind != JsonValueKind.String)
            throw new ArgumentException("Required field missing: " + field);
        return value.GetString() ?? "";
    }

    private static string Resolve(string root, string relative)
    {
        if (relative.Length > 320 || relative.Contains('\0') || relative.IndexOf(':') >= 0 ||
            Path.IsPathRooted(relative) || relative.StartsWith('~'))
            throw new UnauthorizedAccessException("Absolute or invalid paths are not permitted.");
        string[] parts = relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string segment in parts)
            if (segment == ".." || ForbiddenSegments.Contains(segment) || segment.EndsWith(".key", StringComparison.OrdinalIgnoreCase) ||
                segment.StartsWith(".env", StringComparison.OrdinalIgnoreCase) ||
                segment.Contains("token", StringComparison.OrdinalIgnoreCase) ||
                segment.Contains("credential", StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Path is outside the approved project source area.");
        string full = Path.GetFullPath(Path.Combine(root, relative));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.Equals(root, comparison) && !full.StartsWith(root + Path.DirectorySeparatorChar, comparison))
            throw new UnauthorizedAccessException("Path escapes the configured project root.");
        string cursor = root;
        if ((File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Linked project roots are not allowed.");
        foreach (string segment in parts)
        {
            cursor = Path.Combine(cursor, segment);
            if ((File.Exists(cursor) || Directory.Exists(cursor)) &&
                (File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("Reparse points and symbolic links are not allowed.");
        }
        return full;
    }

    private static bool IsText(string content) =>
        !content.Any(c => char.IsControl(c) && c is not ('\t' or '\r' or '\n' or '\f'));

    private static async Task<bool> ExistingFileIsTextAsync(string path, CancellationToken ct)
    {
        // Stream existing files so large files do not require an oversized allocation.
        using var reader = new StreamReader(path, StrictUtf8, detectEncodingFromByteOrderMarks: true);
        char[] buffer = new char[4096];
        try
        {
            int count;
            while ((count = await reader.ReadAsync(buffer.AsMemory(), ct)) != 0)
                if (!IsText(new string(buffer, 0, count))) return false;
            return true;
        }
        catch (DecoderFallbackException) { return false; }
    }
    private static async Task<string> BuildAsync(string directory, string tool, CancellationToken cancellationToken)
    {
        string program;
        string[] arguments;
        switch (tool)
        {
            case "dotnet-build": program = "dotnet"; arguments = new[] { "build", "--nologo" }; break;
            case "dotnet-test": program = "dotnet"; arguments = new[] { "test", "--nologo" }; break;
            case "cmake-build": program = "cmake"; arguments = new[] { "--build", "." }; break;
            case "ctest": program = "ctest"; arguments = new[] { "--output-on-failure" }; break;
            case "make": program = "make"; arguments = Array.Empty<string>(); break;
            case "ninja": program = "ninja"; arguments = Array.Empty<string>(); break;
            default: return "[error] Build tool not allowlisted.";
        }
        var psi = new ProcessStartInfo(program)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string arg in arguments) psi.ArgumentList.Add(arg);
        using var proc = new Process { StartInfo = psi };
        proc.Start();
        Task<string> stdout = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderr = proc.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(95));
        try { await proc.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            return "[error] Build cancelled or timed out after 95 seconds.";
        }
        string output = "[exit " + proc.ExitCode + "]\n" + await stdout.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken) +
            "\n" + await stderr.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken);
        if (proc.ExitCode != 0) output = "[error] " + output;
        return output.Length > 14_000 ? output[..14_000] + "\n[truncated]" : output;
    }
}


