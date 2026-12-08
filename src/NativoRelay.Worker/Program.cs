using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using NativoAgent.Browser;

string url = Environment.GetEnvironmentVariable("NATIVO_RELAY_URL") ?? "";
string token = Environment.GetEnvironmentVariable("NATIVO_RELAY_WORKER_TOKEN") ?? "";
string device = Environment.GetEnvironmentVariable("NATIVO_RELAY_DEVICE") ?? Environment.MachineName.ToLowerInvariant().Replace(' ', '-');
if (!Uri.TryCreate(url, UriKind.Absolute, out var relay) ||
    (relay.Scheme != "https" && !(relay.Scheme == "http" && relay.IsLoopback)) ||
    token.Length < 32 || !System.Text.RegularExpressions.Regex.IsMatch(device, "^[a-zA-Z0-9_-]{1,48}$"))
{
    Console.Error.WriteLine("Set NATIVO_RELAY_URL (HTTPS or loopback HTTP), NATIVO_RELAY_WORKER_TOKEN and NATIVO_RELAY_DEVICE.");
    return;
}

bool remoteShell = Environment.GetEnvironmentVariable("NATIVO_REMOTE_SHELL") == "on";
bool autoApprove = Environment.GetEnvironmentVariable("NATIVO_REMOTE_APPROVAL") == "off";
string agentRoot = Environment.GetEnvironmentVariable("NATIVO_AGENT_PROJECT_ROOT") ?? "";
string projectsRoot = Environment.GetEnvironmentVariable("NATIVO_PROJECTS_DIR") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Projects");
using var http = new HttpClient { BaseAddress = relay, Timeout = TimeSpan.FromSeconds(25) };
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
var browser = new BrowserAgent();
bool browserNeedsRestart = false;
var supervisor = new BackgroundProcessSupervisor(device);
Console.WriteLine($"NativoRelay.Worker '{device}' → {relay.GetLeftPart(UriPartial.Authority)} (outbound connection)");
Console.WriteLine($"Remote shell: {(remoteShell ? "enabled" : "DISABLED")}; approval: {(autoApprove ? "disabled — high risk" : "required")}");
Console.WriteLine($"Agent project root: {(string.IsNullOrWhiteSpace(agentRoot) ? "NOT CONFIGURED" : agentRoot)}");
Console.WriteLine("Persistent processes require an explicit allowlist and local approval regardless of general settings.");
Console.WriteLine("Ctrl+C cancels the active task and stops this worker without killing persistent services.");
using var gate = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; gate.Cancel(); };

while (!gate.IsCancellationRequested)
{
    try
    {
        using var pollResponse = await http.PostAsJsonAsync("api/worker/poll",
            new { device, platform = Environment.OSVersion.ToString() }, gate.Token);
        pollResponse.EnsureSuccessStatusCode();
        if (pollResponse.StatusCode == System.Net.HttpStatusCode.NoContent)
        {
            await Task.Delay(1500, gate.Token);
            continue;
        }
        using var job = await JsonDocument.ParseAsync(
            await pollResponse.Content.ReadAsStreamAsync(gate.Token), cancellationToken: gate.Token);
        string id = job.RootElement.GetProperty("id").GetString() ?? "";
        string action = job.RootElement.GetProperty("action").GetString() ?? "";
        var jobArgs = job.RootElement.GetProperty("args");
        bool success = false;
        string result;
        Console.WriteLine($"[job] starting {action} ({id[..Math.Min(id.Length, 8)]})");
        using var jobLimit = CancellationTokenSource.CreateLinkedTokenSource(gate.Token);
        // A foreground job must finish; use process.start for servers or VMs that must stay open.
        jobLimit.CancelAfter(action == "shell.run" ? TimeSpan.FromMinutes(12) : TimeSpan.FromSeconds(120));
        using var heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(gate.Token);
        Task heartbeat = HeartbeatAsync(http, device, id, heartbeatStop.Token);
        try
        {
            if (browserNeedsRestart && action.StartsWith("browser.", StringComparison.Ordinal))
                throw new InvalidOperationException("Browser was interrupted during a previous job. Restart the worker before using browser.* again.");
            result = await ExecuteAsync(action, jobArgs, browser, supervisor, remoteShell,
                autoApprove, projectsRoot, agentRoot, jobLimit.Token).WaitAsync(jobLimit.Token);
            success = !result.StartsWith("[error]", StringComparison.OrdinalIgnoreCase) &&
                !result.StartsWith("[denied]", StringComparison.OrdinalIgnoreCase);
        }
        catch (OperationCanceledException)
        {
            if (action.StartsWith("browser.", StringComparison.Ordinal)) browserNeedsRestart = true;
            result = gate.IsCancellationRequested ? "[cancelled] Ctrl+C no worker." :
                "[error] 120-second timeout: use process.start for persistent services.";
        }
        catch (TimeoutException)
        {
            if (action.StartsWith("browser.", StringComparison.Ordinal)) browserNeedsRestart = true;
            result = "[error] Operation timed out.";
        }
        catch (Exception ex)
        {
            result = $"[{ex.GetType().Name}] {ex.Message}";
        }
        finally
        {
            await heartbeatStop.CancelAsync();
            try { await heartbeat; } catch (OperationCanceledException) { }
        }
        Console.WriteLine($"[job] {(success ? "completed" : "failed")}: {action} ({result[..Math.Min(result.Length, 180)]})");
        // Reporting must not use the already-cancelled worker token, otherwise Ctrl+C leaves a stuck job.
        using var reportDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            using var report = await http.PostAsJsonAsync("api/worker/report",
                new { id, device, success, result }, reportDeadline.Token);
            report.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        { Console.Error.WriteLine($"[relay] Could not report job completion: {ex.GetType().Name}"); }
    }
    catch (OperationCanceledException) when (gate.IsCancellationRequested) { break; }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"[relay] {ex.GetType().Name}: {ex.Message}");
        try { await Task.Delay(3000, gate.Token); } catch (OperationCanceledException) { break; }
    }
 }
try { await browser.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(7)); }
catch (TimeoutException) { Console.Error.WriteLine("[browser] Browser shutdown was slow; exiting the worker without waiting indefinitely."); }

static async Task HeartbeatAsync(HttpClient http, string device, string id, CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/worker/heartbeat", new { device, id }, ct);
            if (!response.IsSuccessStatusCode) Console.Error.WriteLine($"[heartbeat] HTTP {(int)response.StatusCode}");
            await Task.Delay(TimeSpan.FromSeconds(8), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
        catch (HttpRequestException) { try { await Task.Delay(TimeSpan.FromSeconds(8), ct); } catch (OperationCanceledException) { break; } }
    }
}

static async Task<string> ExecuteAsync(string action, JsonElement args, BrowserAgent browser,
    BackgroundProcessSupervisor supervisor, bool remoteShell, bool autoApprove,
    string projectsRoot, string agentRoot, CancellationToken ct)
{
    string Arg(string key) => args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var x) &&
        x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : "";
    int ArgPid() => args.ValueKind == JsonValueKind.Object && args.TryGetProperty("pid", out var x) &&
        x.TryGetInt32(out int pid) ? pid : 0;
    bool Force() => args.ValueKind == JsonValueKind.Object && args.TryGetProperty("force", out var x) &&
        x.ValueKind is JsonValueKind.True;
    if (action.StartsWith("workspace.", StringComparison.Ordinal))
        return await ScopedWorkspace.ExecuteAsync(action, args, agentRoot,
            (detail, token) => ApproveAsync(detail, autoApprove, token), ct);
    switch (action)
    {
        case "system.info":
            return $"Machine: {Environment.MachineName}\nOS: {Environment.OSVersion}\nArchitecture: {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}\nLogical CPUs: {Environment.ProcessorCount}\nProject directory: {agentRoot}\nShell enabled: {remoteShell}";
        case "projects.list":
            return Directory.Exists(projectsRoot)
                ? "Projects in " + projectsRoot + ":\n" + string.Join("\n", Directory.GetDirectories(projectsRoot).Take(100).Select(Path.GetFileName))
                : $"Folder not found: {projectsRoot}";
        case "gpu.info": return await GpuInfoAsync(ct);
        case "browser.open": return await browser.OpenAsync(Arg("url")).WaitAsync(ct);
        case "browser.read": return await browser.ReadAsync().WaitAsync(ct);
        case "browser.screenshot": return "data:image/jpeg;base64," + await browser.ScreenshotBase64Async().WaitAsync(ct);
        case "browser.click":
            if (!await ApproveAsync($"Click {Arg("selector")}", autoApprove, ct)) return "[denied] on this computer.";
            return await browser.ClickAsync(Arg("selector")).WaitAsync(ct);
        case "browser.fill":
            if (!await ApproveAsync($"Fill field {Arg("selector")}", autoApprove, ct)) return "[denied] on this computer.";
            return await browser.FillAsync(Arg("selector"), Arg("value")).WaitAsync(ct);
        case "shell.run":
            if (!remoteShell) return "[denied] Remote shell is disabled. Set NATIVO_REMOTE_SHELL=on only when necessary.";
            string command = Arg("command");
            if (!await ApproveAsync($"Remote command: {command}", autoApprove, ct)) return "[denied] on this computer.";
            return await RunShellAsync(command, 600, ct, Directory.Exists(agentRoot) ? agentRoot : null);
        case "process.start":
            if (!remoteShell) return "[denied] Enable remote shell if you need to start persistent processes.";
            // Deliberately require local approval even when ordinary shell has auto-approval.
            if (!await ApproveAsync($"START PERSISTENT PROCESS: {Arg("program")} {Arg("arguments")}", false, ct))
                return "[denied] Persistent process was not authorized.";
            return supervisor.Start(Arg("program"), Arg("arguments"), Arg("workingDirectory"));
        case "process.status": return supervisor.Status(ArgPid());
        case "process.stop":
            if (!remoteShell) return "[denied] Remote shell is disabled.";
            if (!await ApproveAsync($"STOP TRACKED PROCESS PID {ArgPid()} (force={Force()})", false, ct))
                return "[denied] Process was not stopped.";
            return await supervisor.StopAsync(ArgPid(), Force(), ct);
        default: throw new InvalidOperationException("Unknown action.");
    }
}

static async Task<bool> ApproveAsync(string detail, bool autoApprove, CancellationToken ct)
{
    if (autoApprove) return true;
    Console.WriteLine($"\n[LOCAL APPROVAL] {detail}");
    if (Console.IsInputRedirected || !Environment.UserInteractive)
    {
        Console.Error.WriteLine("[approval] No interactive console. Use the desktop Worker launcher for actions that require approval.");
        return false;
    }
    Console.Write("Type YES on the worker computer within 90 seconds: ");
    try
    {
        // WaitAsync also handles consoles whose ReadLineAsync does not honor cancellation reliably.
        string? answer = await Console.In.ReadLineAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(90), ct);
        return string.Equals(answer?.Trim(), "YES", StringComparison.OrdinalIgnoreCase);
    }
    catch (TimeoutException) { Console.WriteLine("[approval] Timeout expired."); return false; }
}

static async Task<string> GpuInfoAsync(CancellationToken ct)
{
    string result = await RunProcessAsync("nvidia-smi", "--query-gpu=name,memory.total,memory.used,utilization.gpu --format=csv,noheader", 10, ct);
    if (!result.StartsWith("[error]", StringComparison.Ordinal)) return result;
    if (OperatingSystem.IsWindows())
        return await RunShellAsync("Get-CimInstance Win32_VideoController | Select-Object -ExpandProperty Name", 10, ct);
    return "nvidia-smi is unavailable. Check the GPU drivers.";
}

static Task<string> RunShellAsync(string command, int timeoutSeconds, CancellationToken ct, string? workingDirectory = null)
{
    string exe = OperatingSystem.IsWindows() ? "powershell.exe" : "/bin/bash";
    return RunProcessAsync(exe, "", timeoutSeconds, ct, shellCommand: command, workingDirectory: workingDirectory);
}

static async Task<string> RunProcessAsync(string program, string arguments, int seconds,
    CancellationToken cancellationToken, string? shellCommand = null, string? workingDirectory = null)
{
    var psi = new ProcessStartInfo(program)
    {
        RedirectStandardOutput = true, RedirectStandardError = true,
        UseShellExecute = false, CreateNoWindow = true
    };
    if (!string.IsNullOrWhiteSpace(workingDirectory)) psi.WorkingDirectory = workingDirectory;
    if (shellCommand is not null)
    {
        if (OperatingSystem.IsWindows())
        { psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-NonInteractive"); psi.ArgumentList.Add("-Command"); }
        else psi.ArgumentList.Add("-lc");
        psi.ArgumentList.Add(shellCommand);
    }
    else foreach (string arg in arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)) psi.ArgumentList.Add(arg);
    try
    {
        using var proc = new Process { StartInfo = psi };
        proc.Start();
        Task<string> stdout = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderr = proc.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        try { await proc.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception) { }
            return cancellationToken.IsCancellationRequested ? "[error] Cancelled by operator." : "[error] Timeout exceeded.";
        }
        // A child may have inherited stdout/stderr handles and remain alive after PowerShell exits.
        // Never await such pipes indefinitely.
        string output;
        try
        {
            output = (proc.ExitCode == 0 ? "" : "[error] ") + $"[exit {proc.ExitCode}]\n" +
                await stdout.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken) + "\n" +
                await stderr.WaitAsync(TimeSpan.FromSeconds(3), cancellationToken);
        }
        catch (TimeoutException)
        { output = (proc.ExitCode == 0 ? "" : "[error] ") + $"[exit {proc.ExitCode}]\n[Incomplete output: a child process still holds an output pipe open. Use process.start for persistent services.]"; }
        return output.Length > 14000 ? output[..14000] + "\n[truncated]" : output;
    }
    catch (System.ComponentModel.Win32Exception ex) { return $"[error] {ex.Message}"; }
}


