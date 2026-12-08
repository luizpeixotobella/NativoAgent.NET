using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

// Runs on the Relay host. The Worker alone performs file operations and builds.
// Access requires an explicit /agent command, a live designated Worker and opt-in permissions.
internal sealed class AgentWorkerBridge(RelayState state)
{
    private readonly string _device = Environment.GetEnvironmentVariable("NATIVO_AGENT_DEVICE")?.Trim() ?? "";
    private readonly bool _enabled = Environment.GetEnvironmentVariable("NATIVO_AGENT_MODE") == "on";



    public bool Available => _enabled && Regex.IsMatch(_device, "^[a-zA-Z0-9_-]{1,48}$") &&
        state.Devices.TryGetValue(_device, out var worker) &&
        DateTimeOffset.UtcNow - worker.LastSeenUtc < TimeSpan.FromSeconds(25);

    public string Status => !_enabled ? "Agent mode is disabled. Configure it explicitly in Control Center." :
        string.IsNullOrEmpty(_device) ? "Set NATIVO_AGENT_DEVICE to the intended desktop Worker." :
        !Available ? $"Worker '{_device}' is offline. Start the Worker before using /agent." :
        $"Worker '{_device}' online; native shell permission is controlled on the Worker.";

    public async Task<string> ExecuteAsync(string action, JsonElement args, CancellationToken ct)
    {
        if (!_enabled || string.IsNullOrEmpty(_device)) return "[denied] " + Status;
        while (!Available) { ct.ThrowIfCancellationRequested(); await Task.Delay(TimeSpan.FromSeconds(3), ct); }
        if (action is not ("shell.run" or "system.info" or "browser.open" or "browser.read" or "browser.click" or "browser.fill"))
            return "[denied] The model requested an unrecognized operation.";
        if (args.ValueKind != JsonValueKind.Object) return "[error] Tool arguments must be an object.";
        bool StringField(string key) => args.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String;
        if (action == "shell.run" && (!StringField("command") || string.IsNullOrWhiteSpace(args.GetProperty("command").GetString())))
            return "[error] A native command is required.";
        if (action == "browser.open" && !StringField("url")) return "[error] URL required.";
        if ((action is "browser.click" or "browser.fill") && !StringField("selector")) return "[error] CSS selector required.";
        if (action == "browser.fill" && !StringField("value")) return "[error] Field value required.";
        if (state.Jobs.Count >= 900) return "[error] Worker queue is full.";
        var job = new RelayJob(Guid.NewGuid().ToString("N"), _device, action, args.Clone());
        state.Jobs[job.Id] = job;
        state.Queues.GetOrAdd(_device, _ => new ConcurrentQueue<RelayJob>()).Enqueue(job);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(action == "shell.run" ? TimeSpan.FromMinutes(13) : TimeSpan.FromSeconds(150));
        try
        {
            while (true)
            {
                await Task.Delay(400, deadline.Token);
                lock (job)
                {
                    if (job.Status is "done" or "failed")
                    {
                        string result = (job.Success == true ? "[done] " : "[error] ") + (job.Result ?? "No result returned.");
                        // Agent-owned job has now been consumed; the chat retains its own evidence/audit.
                        // Do not fill the live queue permanently with hundreds of old completed actions.
                        state.Jobs.TryRemove(job.Id, out _);
                        return result;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // A queued task must not unexpectedly execute after the requester has gone away.
            lock (job)
            {
                if (job.Status == "queued")
                {
                    job.Status = "failed";
                    job.Success = false;
                    job.Result = "Cancelled before dispatch.";
                    job.CompletedUtc = DateTimeOffset.UtcNow;
                }
            }
            if (ct.IsCancellationRequested) throw;
            return "[error] Worker result uncertain: deadline exceeded after dispatch. Inspect actual state before repeating a side effect.";
        }
    }
}





