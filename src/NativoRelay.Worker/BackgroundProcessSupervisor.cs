using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

// Processes started here intentionally outlive the worker. Never stop an untracked PID.
internal sealed class BackgroundProcessSupervisor
{
    private sealed record TrackedProcess(int Pid, string Executable, long StartTicksUtc);
    private readonly string _file;
    private readonly object _mutex = new();
    private readonly Dictionary<int, TrackedProcess> _processes = new();
    private readonly HashSet<string> _allowed;

    public BackgroundProcessSupervisor(string device)
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".nativoagent", "worker", device);
        Directory.CreateDirectory(root);
        _file = Path.Combine(root, "background-processes.json");
        _allowed = (Environment.GetEnvironmentVariable("NATIVO_BG_ALLOWLIST") ?? "")
            .Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(x => Path.GetFileName(x) ?? "")
            .Where(x => x.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(_file))
            {
                foreach (var item in JsonSerializer.Deserialize<List<TrackedProcess>>(File.ReadAllText(_file)) ?? new())
                    _processes[item.Pid] = item;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[background] Process registry could not be loaded: {ex.GetType().Name}. Old PIDs will not be stopped.");
        }
    }

    public string Start(string executable, string arguments, string workingDirectory)
    {
        string filename = Path.GetFileName(executable) ?? "";
        if (string.IsNullOrWhiteSpace(filename) || !_allowed.Contains(filename))
            throw new InvalidOperationException("Executable not allowed. Set NATIVO_BG_ALLOWLIST to an explicit list of permitted executable names.");
        if (string.IsNullOrWhiteSpace(workingDirectory))
            workingDirectory = Environment.CurrentDirectory;
        workingDirectory = Path.GetFullPath(workingDirectory);
        if (!Directory.Exists(workingDirectory))
            throw new DirectoryNotFoundException("Working directory does not exist.");
        var psi = new ProcessStartInfo(executable)
        {
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            // On Windows, launch a separate process rather than retaining its redirected pipes.
            UseShellExecute = OperatingSystem.IsWindows(),
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            RedirectStandardInput = false,
            CreateNoWindow = !OperatingSystem.IsWindows()
        };
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Process did not start.");
        int id = process.Id;
        long start = process.StartTime.ToUniversalTime().Ticks;
        lock (_mutex)
        {
            _processes[id] = new TrackedProcess(id, filename, start);
            Save();
        }
        return $"Persistent process started: PID {id}, executable {filename}. The worker can restart without stopping it. Use process.status for details.";
    }

    public string Status(int pid)
    {
        lock (_mutex)
        {
            if (pid == 0) return string.Join("\n", _processes.Values.OrderBy(x => x.Pid).Select(x => Describe(x)));
            return _processes.TryGetValue(pid, out var item) ? Describe(item) : "PID is not tracked by the supervisor.";
        }
    }

    public async Task<string> StopAsync(int pid, bool force, CancellationToken cancellationToken)
    {
        TrackedProcess? tracked;
        lock (_mutex) _processes.TryGetValue(pid, out tracked);
        if (tracked is null) return "PID not tracked. No process was stopped.";
        if (!TryGet(tracked, out var process)) return "Process already exited or PID was reused. No action taken.";
        using (process)
        {
            if (!force)
            {
                if (!process.CloseMainWindow()) return "Process has no main window for graceful shutdown. Retry with force=true only when necessary.";
                try { await process.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(8), cancellationToken); }
                catch (TimeoutException) { return "Shutdown request was sent, but the process is still running."; }
            }
            else
            {
                process.Kill(entireProcessTree: true);
                try { await process.WaitForExitAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(8), cancellationToken); }
                catch (TimeoutException) { return "Forced shutdown was requested, but exit could not be confirmed."; }
            }
        }
        lock (_mutex) { _processes.Remove(pid); Save(); }
        return $"Supervised process {pid} stopped.";
    }

    private static string Describe(TrackedProcess item)
    {
        bool running = TryGet(item, out var p);
        p?.Dispose();
        return $"PID {item.Pid} · {item.Executable} · {(running ? "running" : "exited or replaced")}";
    }

    private static bool TryGet(TrackedProcess item, [NotNullWhen(true)] out Process? process)
    {
        process = null;
        try
        {
            process = Process.GetProcessById(item.Pid);
            if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != item.StartTicksUtc)
            { process.Dispose(); process = null; return false; }
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { process?.Dispose(); process = null; return false; }
    }

    private void Save()
    {
        string temp = _file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_processes.Values.ToList()));
        File.Move(temp, _file, overwrite: true);
    }
}
