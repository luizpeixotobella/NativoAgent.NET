using NativoAgent;
using System.Collections.Concurrent;
using System.Text.Json;

// Autonomous chat execution. There is no Mission store, no Resume and no blocked state.
// One active background run per chat; Worker permissions still determine which project
// files and actions are available. The operator can stop a running chat agent.
internal sealed class ChatAgentRunner
{
    private readonly RelayChatService _chat;
    private readonly AgentWorkerBridge _bridge;
    private readonly ConcurrentDictionary<string, ChatAgentRunView> _runs = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _tokens = new();
    private readonly object _sync = new();
    private readonly string _directory;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public ChatAgentRunner(RelayChatService chat, AgentWorkerBridge bridge)
    {
        _chat = chat;
        _bridge = bridge;
        _directory = _chat.AgentRunsFolder;
        Directory.CreateDirectory(_directory);
        foreach (string path in Directory.EnumerateFiles(_directory, "*.json"))
        {
            try
            {
                var saved = JsonSerializer.Deserialize<ChatAgentRunView>(File.ReadAllText(path));
                if (saved is null || !ValidSession(saved.SessionId)) continue;
                if (saved.Status is "running" or "stopping")
                {
                    // Never pretend an action completed across a process crash.
                    saved.Status = "interrupted";
                    saved.Latest = "Relay restarted during execution. Check Worker audit before sending a new chat request.";
                    saved.LastTool = "";
                    saved.UpdatedUtc = DateTimeOffset.UtcNow;
                    Persist(saved);
                }
                _runs[saved.SessionId] = saved;
            }
            catch (Exception)
            {
                // Ignore a corrupt prior checkpoint rather than failing Relay startup.
            }
        }
    }

    private static bool ValidSession(string id) =>
        id.Length == 32 && id.All(static c => char.IsAsciiHexDigit(c));

    public ChatAgentRunView? Get(string sessionId)
    {
        lock (_sync)
            return _runs.TryGetValue(sessionId, out var run) ? Copy(run) : null;
    }

    public bool IsRunning(string sessionId)
    {
        lock (_sync)
            return _tokens.ContainsKey(sessionId) ||
                (_runs.TryGetValue(sessionId, out var run) && (run.Status is "running" or "stopping"));
    }

    public async Task<ChatAgentRunView?> StartAsync(string sessionId, string goal)
    {
        if (!ValidSession(sessionId) || _chat.Get(sessionId) is null)
            throw new FileNotFoundException("Conversation not found.");
        goal = goal.Trim();
        if (goal.Length is < 3 or > 6000) throw new ArgumentException("Invalid agent request length.");
        ChatAgentRunView run;
        CancellationTokenSource cts = new();
        lock (_sync)
        {
            if (_tokens.ContainsKey(sessionId) ||
                (_runs.TryGetValue(sessionId, out var prior) && (prior.Status is "running" or "stopping")))
            {
                cts.Dispose();
                return null;
            }
            var savedNotes = _runs.TryGetValue(sessionId, out var old) ? old.Evidence.TakeLast(8).ToList() : new List<ChatAgentEvidence>();
            run = new ChatAgentRunView
            {
                Id = Guid.NewGuid().ToString("N"), SessionId = sessionId,
                Goal = goal, Status = "running", Latest = "Starting autonomous chat agent...",
                StartedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow,
                Evidence = savedNotes
            };
            _runs[sessionId] = run;
            _tokens[sessionId] = cts;
            Persist(run);
        }
        try
        {
            await _chat.AppendBackgroundAgentMessageAsync(sessionId, "user", goal);
        }
        catch
        {
            Update(run, s => { s.Status = "error"; s.Latest = "Could not save the chat request."; });
            lock (_sync) { _tokens.TryRemove(sessionId, out _); }
            cts.Dispose();
            throw;
        }
        _ = Task.Run(() => ExecuteAsync(run, cts));
        return Get(sessionId);
    }

    public ChatAgentRunView? Stop(string sessionId)
    {
        CancellationTokenSource? cancel = null;
        ChatAgentRunView? result;
        lock (_sync)
        {
            if (!_runs.TryGetValue(sessionId, out var run)) return null;
            if (run.Status == "running" && _tokens.TryGetValue(sessionId, out var token))
            {
                run.Status = "stopping";
                run.Latest = "Stop requested. Waiting for the current tool boundary.";
                run.UpdatedUtc = DateTimeOffset.UtcNow;
                Persist(run);
                cancel = token;
            }
            result = Copy(run);
        }
        // Cancel outside the state lock. Cancellation callbacks can execute synchronously.
        try { cancel?.Cancel(); }
        catch (ObjectDisposedException) { /* run just finished */ }
        return result;
    }

    private async Task ExecuteAsync(ChatAgentRunView run, CancellationTokenSource cts)
    {
        string final = "";
        try
        {
            while (!cts.IsCancellationRequested)
            {
                if (!_bridge.Available || !_chat.IsLoggedIn)
                {
                    Update(run, s => s.Latest = "Waiting for Worker/provider connection...");
                    await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
                    continue;
                }
                string prompt = run.Goal;
                Update(run, s => s.Latest = "Working in one continuous agent conversation...");
                AgentCycleResult result = await _chat.RunAgentCycleAsync(
                    run.SessionId, prompt,
                    async (action, arguments, token) =>
                    {
                        string path = arguments.TryGetProperty("command", out JsonElement element) &&
                            element.ValueKind == JsonValueKind.String ? element.GetString() ?? "" : "";
                        string output = await _bridge.ExecuteAsync(action, arguments, token);
                        bool ok = !output.StartsWith("[error]", StringComparison.OrdinalIgnoreCase) &&
                                  !output.StartsWith("[denied]", StringComparison.OrdinalIgnoreCase);
                        // Do not discard actual tool results at the next batch boundary.
                        Update(run, s =>
                        {
                            s.Evidence.Add(new ChatAgentEvidence(action, path[..Math.Min(path.Length, 200)], ok,
                                output[..Math.Min(output.Length, _chat.Provider == "ghost" ? 750 : 2100)]));
                            if (s.Evidence.Count > 24) s.Evidence.RemoveRange(0, s.Evidence.Count - 24);
                            s.Latest = $"{action}: {(ok ? "done" : "failed")}";
                            s.Actions++; if (ok) s.Succeeded++;
                        });
                        return output;
                    },
                    onProgress: message => { Update(run, s => s.Latest = message.Length > 300 ? message[..300] : message); return Task.CompletedTask; },
                    onToolStart: (action, path) =>
                    {
                        Update(run, s => { s.LastTool = action + " " + path; s.Latest = "Executing " + action; });
                        return Task.CompletedTask;
                    },
                    onToolFinish: (_, _) =>
                    {
                        Update(run, s => s.LastTool = "");
                        return Task.CompletedTask;
                    },
                    stopRequested: () => cts.IsCancellationRequested,
                    continuousMission: true,
                    recordTurn: false,
                    cancellationToken: cts.Token);
                Update(run, s =>
                {
                    s.Cycles++;


                    s.LastReply = result.Reply[..Math.Min(result.Reply.Length, 2400)];
                    s.Latest = $"Work continued: {s.Succeeded}/{s.Actions} tool calls succeeded.";
                });
                final = result.Reply;
                if (result.NeedsReview)
                {
                    Update(run, s =>
                    {
                        s.Status = "interrupted";
                        s.Latest = "A Worker result is uncertain. Check the Worker log before asking for another change.";
                    });
                    break;
                }
                if (result.Completed)
                {
                    Update(run, s => { s.Status = "completed"; s.Latest = "The agent returned its final response."; });
                    break;
                }
                // No repeat blocker, no mission cycle ceiling and no Resume requirement.
                // Delay briefly when the model supplies no tool calls, to avoid a busy loop.
                if (result.Calls == 0) await Task.Delay(TimeSpan.FromSeconds(3), cts.Token);
            }
            if (cts.IsCancellationRequested)
            {
                Update(run, s =>
                {
                    s.Status = "stopped";
                    s.Latest = "Stopped by operator. An already dispatched Worker action may still finish.";
                });
                final = "Agent stopped by operator. Check the Worker log for any in-flight action.";
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            Update(run, s =>
            {
                s.Status = "stopped";
                s.Latest = "Stopped by operator. Check any in-flight Worker operation.";
            });
            final = "Agent stopped by operator. Inspect the Worker log before restarting an interrupted edit.";
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ChatAgentRunner] {ex.GetType().Name} at {ex.TargetSite?.DeclaringType?.FullName}.{ex.TargetSite?.Name}.");
            final = ex switch
            {
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden }
                    => "Access denied upstream. Check provider credentials on the Relay, not the phone token.",
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests }
                    => "Request limit reached. Check quota or wait before retrying.",
                HttpRequestException { StatusCode: { } code }
                    => $"Upstream HTTP {(int)code}. Check the Relay endpoint and model configuration.",
                HttpRequestException => "Connection failed. Check network and model availability on the Relay.",
                OperationCanceledException => "Request timed out. Check run history before retrying.",
                _ => $"Agent interrupted by {ex.GetType().Name}. Check the server log."
            };
            Update(run, s => { s.Status = "error"; s.Latest = final; });
        }
        finally
        {
            ChatAgentRunView? snapshot = Get(run.SessionId);
            if (snapshot is { Status: "running" or "stopping" })
                Update(run, s => { s.Status = "interrupted"; s.Latest = "Execution ended unexpectedly."; });
            try
            {
                await _chat.AppendBackgroundAgentMessageAsync(run.SessionId, "assistant",
                    string.IsNullOrWhiteSpace(final) ? "Agent stopped without a final result. See the latest activity." : final);
                Update(run, s => s.ResultSaved = true);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[ChatAgentRunner] Could not save final chat entry: {ex.GetType().Name}");
            }
            lock (_sync)
            {
                if (_tokens.TryGetValue(run.SessionId, out var present) && ReferenceEquals(present, cts))
                    _tokens.TryRemove(run.SessionId, out _);
            }
            cts.Dispose();
        }
    }

    private void Update(ChatAgentRunView run, Action<ChatAgentRunView> change)
    {
        lock (_sync)
        {
            change(run);
            run.UpdatedUtc = DateTimeOffset.UtcNow;
            Persist(run);
        }
    }

    private void Persist(ChatAgentRunView run)
    {
        string path = Path.Combine(_directory, run.SessionId + ".json");
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(run, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    private static ChatAgentRunView Copy(ChatAgentRunView s) => new()
    {
        Id = s.Id, SessionId = s.SessionId, Goal = s.Goal, Status = s.Status,
        Cycles = s.Cycles, Actions = s.Actions, Succeeded = s.Succeeded,
        Latest = s.Latest, LastTool = s.LastTool, LastReply = s.LastReply,
        StartedUtc = s.StartedUtc, UpdatedUtc = s.UpdatedUtc,
        Evidence = new List<ChatAgentEvidence>(s.Evidence), ResultSaved = s.ResultSaved
    };
}

internal sealed class ChatAgentRunView
{
    public string Id { get; set; } = "";
    public string SessionId { get; set; } = "";
    public string Goal { get; set; } = "";
    public string Status { get; set; } = "idle";
    public int Cycles { get; set; }
    public int Actions { get; set; }
    public int Succeeded { get; set; }
    public string Latest { get; set; } = "";
    public string LastTool { get; set; } = "";
    public string LastReply { get; set; } = "";
    public bool ResultSaved { get; set; }
    public DateTimeOffset StartedUtc { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public List<ChatAgentEvidence> Evidence { get; set; } = new();
}

internal sealed record ChatAgentEvidence(string Action, string Path, bool Success, string Result);





