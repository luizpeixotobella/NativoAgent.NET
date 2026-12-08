using NativoAgent;

string root = Path.Combine(Path.GetTempPath(), "nativo-chat-test-" + Guid.NewGuid().ToString("N"));
Environment.SetEnvironmentVariable("NATIVO_CHAT_DIR", Path.Combine(root, "chat"));
Environment.SetEnvironmentVariable("NATIVO_WORKSPACE", Path.Combine(root, "workspace"));
try
{
    using (var chat = new RelayChatService())
    {
        var created = chat.Create();
        if (created.Id.Length != 32 || chat.List().Count != 1 || chat.Get(created.Id) is null)
            throw new InvalidOperationException("Could not create persistent chat conversation.");
        if (chat.Get("../../etc/passwd") is not null)
            throw new InvalidOperationException("Unsafe ID accepted.");
        if (chat.Workspace != Path.Combine(root, "workspace"))
            throw new InvalidOperationException("Workspace does not match.");
    }
    Environment.SetEnvironmentVariable("NATIVO_CHAT_PROVIDER", "ghost");
    using (var ghost = new RelayChatService())
    {
        if (!ghost.IsLoggedIn || ghost.Provider != "ghost" || ghost.Model != "ghost")
            throw new InvalidOperationException("The local Ghost provider was not selected.");
    }
    Environment.SetEnvironmentVariable("NATIVO_CHAT_PROVIDER", "api");
    Environment.SetEnvironmentVariable("NATIVO_RELAY_API_KEY", "fake-test-key-not-a-secret");
    Environment.SetEnvironmentVariable("NATIVO_RELAY_MODEL", "test-model");
    using (var api = new RelayChatService())
    {
        if (!api.IsLoggedIn || api.Provider != "api" || api.Model != "test-model")
            throw new InvalidOperationException("API provider credentials or model were not detected.");
    }
    // Regression: a background batch contains the original task plus evidence.
    // Several successful or failed tools can easily push it beyond 6,000 characters.
    string longContinuation = "Continue task with previous tool evidence: " + new string('x', 14000);
    RelayChatService.ValidateAgentTask(longContinuation, continuousMission: true);
    try
    {
        RelayChatService.ValidateAgentTask(longContinuation, continuousMission: false);
        throw new InvalidOperationException("User input length validation was unexpectedly removed.");
    }
    catch (ArgumentException) { }
    // Native shell is the primary tool, not workspace.list/read.
    if (RelayAgentTools.Canonical("nativo_worker.run_command") != "shell.run" ||
        RelayAgentTools.Canonical("worker_run_command") != "shell.run" ||
        RelayAgentTools.Canonical("nativo_worker.list") != "")
        throw new InvalidOperationException("Native tool routing incorrect.");
    string tools = System.Text.Json.JsonSerializer.Serialize(RelayAgentTools.Responses());
    if (!tools.Contains("run_command") || tools.Contains("workspace.list") || tools.Contains("Relative project directory"))
        throw new InvalidOperationException("Native tool schema incorrect.");
    // Run the real service loop with a deterministic fake model. Go beyond both old caps
    // (8 calls and 16 rounds), fail one command, and verify the first result survives.
    using (var api = new RelayChatService())
    {
        string id = api.List()[0].Id;
        int modelCalls = 0, executed = 0;
        var result = await api.RunAgentCycleAsync(id, "Complete the project",
            (action, arguments, ct) =>
            {
                if (action != "shell.run") throw new InvalidOperationException("Wrong native action.");
                executed++;
                return Task.FromResult(executed == 3 ? "[error] Simulated command failure" : "result-" + executed);
            },
            continuousMission: true, recordTurn: false,
            modelStep: (turns, instructions, ct) =>
            {
                modelCalls++;
                string history = System.Text.Json.JsonSerializer.Serialize(turns);
                if (modelCalls > 1 && !history.Contains("result-1"))
                    throw new InvalidOperationException("Lost original tool history.");
                if (modelCalls > 3 && !history.Contains("Simulated command failure"))
                    throw new InvalidOperationException("Forgot failed operation.");
                if (modelCalls == 22)
                    return Task.FromResult(new RelayAgentStep("Finished naturally.", Array.Empty<RelayAgentToolCall>(), Array.Empty<object>()));
                var call = new RelayAgentToolCall("call-" + modelCalls, "worker_run_command", "{\"command\":\"echo test\"}");
                return Task.FromResult(new RelayAgentStep("", new[] { call }, new object[] { new { role = "assistant", content = "step" } }));
            });
        if (executed != 21 || modelCalls != 22 || result.Calls != 21 || result.Succeeded != 20 || !result.Completed || result.NeedsContinuation)
            throw new InvalidOperationException("Continuous loop stopped or restarted unexpectedly.");
    }
    // Ghost Smart Context: an oversized transcript must not overflow the local model.
    var oldHistory = Enumerable.Range(0, 30).Select(i => new RelayChatMessage(
        i % 2 == 0 ? "user" : "assistant",
        $"Long previous turn {i}: " + new string('x', 250), null, DateTimeOffset.UtcNow)).ToList();
    string recap = GhostSmartContext.BuildRecap(oldHistory);
    var compact = GhostSmartContext.Build(oldHistory, "Reply OK.", recap,
        "Local workspace notes", promptBudget: 800);
    if (compact.EstimatedInputTokens > 800)
        throw new InvalidOperationException("Ghost prompt exceeded its configured budget.");
    if (oldHistory.Count != 30 || recap.Length == 0 ||
        !System.Text.Json.JsonSerializer.Serialize(compact.Messages.Last()).Contains("Reply OK."))
        throw new InvalidOperationException("Ghost compact context failed to preserve the user's latest message.");
    try
    {
        GhostSmartContext.Build(oldHistory, new string('z', 5000), recap, "", promptBudget: 800);
        throw new InvalidOperationException("Oversized Ghost input was silently accepted.");
    }
    catch (ArgumentException) { /* The current user message must never be silently truncated. */ }
    Environment.SetEnvironmentVariable("NATIVO_CHAT_PROVIDER", "oauth");
    // Test cross-instance reload (smartphone/Windows consume same persisted chat list).
    using (var reloaded = new RelayChatService())
    {
        if (reloaded.List().Count != 1) throw new InvalidOperationException("Conversation was not persisted.");
        if (reloaded.List()[0].Title != "New conversation") throw new InvalidOperationException("Invalid metadata.");
    }
    Console.WriteLine("OK: chat session creation, readback, persistence and ID validation.");
}
finally
{
    try { Directory.Delete(root, recursive: true); } catch (IOException) { }
}


