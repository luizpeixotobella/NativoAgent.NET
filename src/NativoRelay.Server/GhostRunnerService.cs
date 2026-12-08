using System.Diagnostics;

/// <summary>
/// Optional managed llama.cpp runner. The executable and GGUF model are selected
/// explicitly by the installing operator; there is no implicit shell execution.
/// </summary>
internal sealed class GhostRunnerService(ILogger<GhostRunnerService> log) : BackgroundService
{
    private readonly string? _executable = Environment.GetEnvironmentVariable("NATIVO_GHOST_EXE");
    private readonly string? _modelFile = Environment.GetEnvironmentVariable("NATIVO_GHOST_MODEL_FILE");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(_executable) || string.IsNullOrWhiteSpace(_modelFile)) return;
        if (!File.Exists(_executable) || !File.Exists(_modelFile))
        {
            log.LogError("Ghost runner not started: selected executable or GGUF model not found.");
            return;
        }
        int port = int.TryParse(Environment.GetEnvironmentVariable("NATIVO_GHOST_PORT"), out int requested) &&
            requested is >= 1024 and <= 65535 ? requested : 8181;
        int gpuLayers = int.TryParse(Environment.GetEnvironmentVariable("NATIVO_GHOST_GPU_LAYERS"), out int layers)
            ? Math.Clamp(layers, 0, 99) : 99;
        int context = int.TryParse(Environment.GetEnvironmentVariable("NATIVO_GHOST_CONTEXT"), out int ctx)
            ? Math.Clamp(ctx, 512, 16384) : 2048;
        while (!stoppingToken.IsCancellationRequested)
        {
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo(_executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(_executable)!
            };
            foreach (string value in new[] { "--model", _modelFile, "--host", "127.0.0.1",
                "--port", port.ToString(), "--n-gpu-layers", gpuLayers.ToString(),
                "--ctx-size", context.ToString(), "--alias", "ghost" })
                process.StartInfo.ArgumentList.Add(value);
            try
            {
                process.Start();
                log.LogInformation("Ghost model process started. PID={ProcessId}; localhost port={Port}; GPU layers={GpuLayers}",
                    process.Id, port, gpuLayers);
                Task stdout = ReadLinesAsync(process.StandardOutput, false, stoppingToken);
                Task stderr = ReadLinesAsync(process.StandardError, true, stoppingToken);
                await process.WaitForExitAsync(stoppingToken);
                await Task.WhenAll(stdout, stderr);
                if (!stoppingToken.IsCancellationRequested)
                    log.LogWarning("Ghost model process exited with code {Code}; restarting in 5 seconds.", process.ExitCode);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
            {
                log.LogError("Ghost model process could not start: {Category}", ex.GetType().Name);
            }
            finally
            {
                try { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); } }
                catch (Exception) { /* shutdown; no rethrow */ }
            }
            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ReadLinesAsync(StreamReader reader, bool error, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && await reader.ReadLineAsync(token) is { } line)
            {
                if (line.Length > 300) line = line[..300];
                // Never log requests/prompt text, file paths or tokens from model output.
                if (error && (line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("CUDA", StringComparison.OrdinalIgnoreCase)))
                    log.LogWarning("Ghost backend reported a diagnostic (details suppressed; check llama.cpp locally).");
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
    }
}
