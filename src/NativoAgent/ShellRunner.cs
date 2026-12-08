using System.Diagnostics;
using System.Text;

namespace NativoAgent;

internal sealed class ShellRunner(AgentSettings settings)
{
    public async Task<string> RunAsync(string command, string workingDirectory)
    {
        if (string.IsNullOrWhiteSpace(command))
            return "[error] Empty command.";

        bool windows = OperatingSystem.IsWindows();
        var startInfo = new ProcessStartInfo
        {
            FileName = windows ? "powershell.exe" : "/bin/bash",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        if (windows)
        {
            startInfo.ArgumentList.Add("-NoLogo");
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-Command");
        }
        else
        {
            startInfo.ArgumentList.Add("-lc");
        }
        startInfo.ArgumentList.Add(command);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return $"[error] Failed to start shell: {ex.Message}";
        }

        Task<(string Text, bool Truncated)> stdout = CaptureAsync(process.StandardOutput, settings.MaxOutputCharacters);
        Task<(string Text, bool Truncated)> stderr = CaptureAsync(process.StandardError, settings.MaxOutputCharacters);

        bool timedOut = false;
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(settings.CommandTimeoutSeconds)))
        {
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                timedOut = true;
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { /* Already exited. */ }
                await process.WaitForExitAsync();
            }
        }

        var output = await stdout;
        var error = await stderr;
        var result = new StringBuilder();
        result.AppendLine(timedOut ? "[timeout exceeded]" : $"[exit code: {process.ExitCode}]");
        if (!string.IsNullOrWhiteSpace(output.Text))
        {
            result.AppendLine("stdout:");
            result.AppendLine(output.Text);
        }
        if (!string.IsNullOrWhiteSpace(error.Text))
        {
            result.AppendLine("stderr:");
            result.AppendLine(error.Text);
        }
        if (output.Truncated || error.Truncated)
            result.AppendLine("[output truncated: increase NATIVO_MAX_OUTPUT if needed]");
        return result.ToString();
    }

    private static async Task<(string Text, bool Truncated)> CaptureAsync(StreamReader reader, int maxCharacters)
    {
        var builder = new StringBuilder();
        char[] buffer = new char[4096];
        bool truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory())) > 0)
        {
            int space = maxCharacters - builder.Length;
            int keep = Math.Min(space, read);
            if (keep > 0) builder.Append(buffer, 0, keep);
            if (keep < read) truncated = true;
        }
        return (builder.ToString(), truncated);
    }
}
