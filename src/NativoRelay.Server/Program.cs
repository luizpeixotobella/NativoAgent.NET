using NativoAgent;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

ServiceConfig.Load();

string phoneToken = Environment.GetEnvironmentVariable("NATIVO_RELAY_PHONE_TOKEN") ?? "";
string workerToken = Environment.GetEnvironmentVariable("NATIVO_RELAY_WORKER_TOKEN") ?? "";
string automationToken = Environment.GetEnvironmentVariable("NATIVO_RELAY_AUTOMATION_TOKEN") ?? "";
if (phoneToken.Length < 32 || workerToken.Length < 32 || phoneToken == workerToken ||
    (automationToken.Length > 0 && (automationToken.Length < 32 || automationToken == phoneToken || automationToken == workerToken)))
{
    Console.Error.WriteLine("Set two different tokens of at least 32 characters: NATIVO_RELAY_PHONE_TOKEN and NATIVO_RELAY_WORKER_TOKEN. Optionally set a distinct NATIVO_RELAY_AUTOMATION_TOKEN.");
    return;
}

var builder = WebApplication.CreateBuilder(args);
if (OperatingSystem.IsWindows()) builder.Host.UseWindowsService();
builder.Services.AddHostedService<GhostRunnerService>();
builder.Services.AddSingleton<RelayState>();
builder.Services.AddSingleton<AgentWorkerBridge>();
builder.Services.AddSingleton<RelayChatService>();
builder.Services.AddSingleton<ChatAgentRunner>();
builder.Services.AddSingleton<RelayRoutines>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RelayRoutines>());
// dotnet run --project from the repository root must still serve the phone PWA.
string repositoryWebRoot = Path.Combine(Directory.GetCurrentDirectory(), "src", "NativoRelay.Server", "wwwroot");
if (Directory.Exists(repositoryWebRoot))
{
    builder.Environment.WebRootPath = repositoryWebRoot;
    builder.Environment.WebRootFileProvider = new PhysicalFileProvider(repositoryWebRoot);
}
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 55_000_000);
var app = builder.Build();
var state = app.Services.GetRequiredService<RelayState>();
var agentBridge = app.Services.GetRequiredService<AgentWorkerBridge>();
var uploads = new RelayUploads();
var agentChat = app.Services.GetRequiredService<RelayChatService>();
var chatAgentRunner = app.Services.GetRequiredService<ChatAgentRunner>();
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["Cache-Control"] = "no-store";
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();

bool Allowed(HttpContext context, string token)
{
    string header = context.Request.Headers.Authorization.ToString();
    if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return false;
    string supplied = header[7..];
    byte[] a = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));
    byte[] b = SHA256.HashData(Encoding.UTF8.GetBytes(token));
    return CryptographicOperations.FixedTimeEquals(a, b);
}
bool ChatOperator(HttpContext c) => Allowed(c, phoneToken);
bool Operator(HttpContext c) => Allowed(c, phoneToken) || (automationToken.Length >= 32 && Allowed(c, automationToken));
bool Worker(HttpContext c) => Allowed(c, workerToken);
bool ValidDevice(string device) => Regex.IsMatch(device, "^[a-zA-Z0-9_-]{1,48}$", RegexOptions.CultureInvariant);
void LogChatError(string endpoint, Exception ex)
{
    // Deliberately avoid exception message/stack: upstream OAuth bodies may contain secrets.
    var m = Regex.Match(ex.Message, @"(?:OAuth HTTP|Responses HTTP|API HTTP|Ghost HTTP)\s+(\d{3})");
    string phase = ex.Message.StartsWith("OAuth HTTP", StringComparison.Ordinal) ? "oauth" :
        ex.Message.StartsWith("Responses HTTP", StringComparison.Ordinal) ? "responses" :
        ex.Message.StartsWith("API HTTP", StringComparison.Ordinal) ? "api" :
        ex.Message.StartsWith("Ghost HTTP", StringComparison.Ordinal) ? "ghost" : "other";
    Console.Error.WriteLine($"[AgentChat] endpoint={endpoint}; exception={ex.GetType().Name}; phase={phase}; upstream_http={(m.Success ? m.Groups[1].Value : "unknown")}");
}

app.MapGet("/api/devices", (HttpContext c) => !Operator(c) ? Results.Unauthorized() :
    Results.Ok(state.Devices.Values.OrderBy(d => d.Id).Select(d => new
    {
        d.Id, d.Platform, d.LastSeenUtc,
        Online = DateTimeOffset.UtcNow - d.LastSeenUtc < TimeSpan.FromSeconds(20)
    })));

app.MapPost("/api/jobs", (HttpContext c, NewJob request) =>
{
    if (!Operator(c)) return Results.Unauthorized();
    if (!ValidDevice(request.Device) || !RelayActions.Allowed.Contains(request.Action)) return Results.BadRequest("Invalid device or action.");
    if (state.Jobs.Count >= 1000) return Results.Problem("Queue is full; export audit data before restarting.", statusCode: 429);
    if (request.Args.ValueKind != JsonValueKind.Object || request.Args.GetRawText().Length > 8000) return Results.BadRequest("Argumentos grandes demais.");
    if (request.Action == "shell.run" && !request.Args.TryGetProperty("command", out _)) return Results.BadRequest("command field is required.");
    var job = new RelayJob(Guid.NewGuid().ToString("N"), request.Device, request.Action, request.Args.Clone());
    state.Jobs[job.Id] = job;
    state.Queues.GetOrAdd(job.Device, _ => new ConcurrentQueue<RelayJob>()).Enqueue(job);
    return Results.Accepted($"/api/jobs/{job.Id}", new { id = job.Id, status = "queued" });
});

app.MapGet("/api/jobs/{id}", (HttpContext c, string id) =>
{
    if (!Operator(c)) return Results.Unauthorized();
    if (!state.Jobs.TryGetValue(id, out RelayJob? job)) return Results.NotFound();
    lock (job)
    {
        if (job.Status == "running" && DateTimeOffset.UtcNow - job.LastHeartbeatUtc > TimeSpan.FromMinutes(3))
        {
            job.Status = "failed";
            job.Success = false;
            job.Result = "No worker heartbeat for over three minutes. The task will NOT be retried automatically.";
            job.CompletedUtc = DateTimeOffset.UtcNow;
        }
        return Results.Ok(new
    {
        job.Id, job.Device, job.Action, job.Status, job.Success, job.Result, job.CreatedUtc, job.CompletedUtc
    });
    }
});

app.MapPost("/api/worker/poll", (HttpContext c, WorkerPoll poll) =>
{
    if (!Worker(c)) return Results.Unauthorized();
    if (!ValidDevice(poll.Device)) return Results.BadRequest();
    state.Devices[poll.Device] = new WorkerInfo(poll.Device, (poll.Platform ?? "")[..Math.Min(poll.Platform?.Length ?? 0, 80)], DateTimeOffset.UtcNow);
    if (state.Queues.TryGetValue(poll.Device, out var queue))
    {
        while (queue.TryDequeue(out var job))
        {
            lock (job)
            {
                if (job.Status != "queued") continue;
                job.LastHeartbeatUtc = DateTimeOffset.UtcNow;
                job.Status = "running";
                return Results.Ok(new { job.Id, job.Action, job.Args });
            }
        }
    }
    return Results.NoContent();
});

app.MapPost("/api/worker/heartbeat", (HttpContext c, WorkerHeartbeat heartbeat) =>
{
    if (!Worker(c)) return Results.Unauthorized();
    if (!ValidDevice(heartbeat.Device)) return Results.BadRequest();
    state.Devices[heartbeat.Device] = new WorkerInfo(heartbeat.Device,
        state.Devices.TryGetValue(heartbeat.Device, out var existing) ? existing.Platform : "",
        DateTimeOffset.UtcNow);
    if (state.Jobs.TryGetValue(heartbeat.Id, out var job) && job.Device == heartbeat.Device)
        lock (job) { if (job.Status == "running") job.LastHeartbeatUtc = DateTimeOffset.UtcNow; }
    return Results.NoContent();
});

app.MapPost("/api/worker/report", (HttpContext c, JobReport report) =>
{
    if (!Worker(c)) return Results.Unauthorized();
    if (!state.Jobs.TryGetValue(report.Id, out RelayJob? job) || job.Device != report.Device) return Results.NotFound();
    lock (job)
    {
        if (job.Status != "running") return Results.Conflict("Task is not running.");
        job.Status = report.Success ? "done" : "failed";
        job.Success = report.Success;
        job.Result = report.Result?.Length > 1_400_000 ? report.Result[..1_400_000] : report.Result;
        job.CompletedUtc = DateTimeOffset.UtcNow;
    }
    return Results.Ok();
});

// Chat sessions are stored separately from OpenClaw memory and shared by authenticated devices.
// Normal chat is text-only; explicit /agent commands use a scoped Worker tool loop.
app.MapGet("/api/chat/status", async Task<IResult> (HttpContext c) =>
{
    if (!ChatOperator(c)) return Results.Unauthorized();
    bool providerOnline = await agentChat.ProviderOnlineAsync(c.RequestAborted);
    return Results.Ok(new { loggedIn = agentChat.IsLoggedIn, providerOnline,
        routines = c.RequestServices.GetRequiredService<RelayRoutines>().Status,
        workspace = agentChat.Workspace, model = agentChat.Model, provider = agentChat.Provider,
        toolsEnabled = agentBridge.Available && agentChat.IsLoggedIn && (agentChat.Provider is "oauth" or "api" or "ghost"),
        agentStatus = agentBridge.Status,
        toolNote = agentChat.Provider == "ghost" ? "Ghost agent tools require llama.cpp --jinja and a compatible tool template." : "",
        version = "1.3.5-native-agent-preview" });
});
app.MapGet("/api/chat/sessions", (HttpContext c) => !ChatOperator(c) ? Results.Unauthorized() :
    Results.Ok(agentChat.List().Select(t => new { t.Id, t.Title, t.UpdatedUtc, messageCount = t.Messages.Count })));
app.MapPost("/api/chat/sessions", (HttpContext c) => !ChatOperator(c) ? Results.Unauthorized() :
    Results.Created("/api/chat/sessions", agentChat.Create()));
app.MapGet("/api/chat/sessions/{id}", (HttpContext c, string id) =>
    !ChatOperator(c) ? Results.Unauthorized() : agentChat.Get(id) is { } thread ? Results.Ok(thread) : Results.NotFound());
app.MapPost("/api/chat/sessions/{id}/messages", async Task<IResult> (HttpContext c, string id, ChatTurnInput input) =>
{
    if (!ChatOperator(c)) return Results.Unauthorized();
    if (agentChat.Get(id) is null) return Results.NotFound();
    if (chatAgentRunner.IsRunning(id)) return Results.Conflict("Agent is still working in this chat. Use Stop Agent if needed.");
    bool isAgentTask = (input.Message ?? "").Trim().StartsWith("/agent ", StringComparison.OrdinalIgnoreCase);
    if (isAgentTask && !agentBridge.Available)
        return Results.Problem(agentBridge.Status, statusCode: 503);
    if (isAgentTask && input.AttachmentId is not null)
        return Results.BadRequest("Agent Mode currently accepts text-only tasks.");
    try
    {
        var question = (input.Message ?? "").Trim();
        if (isAgentTask)
        {
            var run = await chatAgentRunner.StartAsync(id, question[7..]);
            return run is null ? Results.Conflict("Agent already working.") :
                Results.Ok(new { reply = "Agent is working in the background.", sessionId = id });
        }
        var answer = await agentChat.SendAsync(id, question, input.AttachmentId, cancellationToken: c.RequestAborted);
        return Results.Ok(new { reply = answer, sessionId = id });
    }
    catch (ArgumentException ex) { return Results.BadRequest(ex.Message); }
    catch (NotSupportedException ex) { return Results.Problem(ex.Message, statusCode: 422); }
    catch (FileNotFoundException) { return Results.NotFound("Attachment or conversation not found."); }
    catch (InvalidOperationException ex) { LogChatError("messages", ex); return Results.Problem("AI request failed. Check sign-in and server logs.", statusCode: 503); }
    catch (HttpRequestException ex) { LogChatError("messages", ex); return Results.Problem("AI provider unavailable; inspect server logs.", statusCode: 502); }
});
app.MapPost("/api/chat/sessions/{id}/stream", async (HttpContext c, string id, ChatTurnInput input) =>
{
    if (!ChatOperator(c)) { c.Response.StatusCode = 401; return; }
    if (agentChat.Get(id) is null) { c.Response.StatusCode = 404; return; }
    if (chatAgentRunner.IsRunning(id)) { c.Response.StatusCode = 409; return; }
    if (!agentChat.IsLoggedIn) { c.Response.StatusCode = 503; return; }
    string message = input.Message?.Trim() ?? "";
    if (message.StartsWith("/agent ", StringComparison.OrdinalIgnoreCase) &&
        (!agentBridge.Available || input.AttachmentId is not null))
    { c.Response.StatusCode = agentBridge.Available ? 422 : 503; return; }
    if (message.Length is < 1 or > 8000)
    { c.Response.StatusCode = 400; return; }
    c.Response.Headers["X-Accel-Buffering"] = "no";
    c.Response.ContentType = "text/event-stream; charset=utf-8";
    // Serialise writes: heartbeat/status and model deltas must not interleave on SSE.
    using var writeLock = new SemaphoreSlim(1, 1);
    async Task Emit(string kind, object data)
    {
        await writeLock.WaitAsync(c.RequestAborted);
        try
        {
            await c.Response.WriteAsync($"event: {kind}\ndata: {JsonSerializer.Serialize(data)}\n\n", c.RequestAborted);
            await c.Response.Body.FlushAsync(c.RequestAborted);
        }
        finally { writeLock.Release(); }
    }
    using var heartbeatStop = CancellationTokenSource.CreateLinkedTokenSource(c.RequestAborted);
    async Task HeartbeatsAsync()
    {
        try
        {
            while (!heartbeatStop.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), heartbeatStop.Token);
                await Emit("status", new { message = "The AI provider is still processing..." });
            }
        }
        catch (OperationCanceledException) when (heartbeatStop.IsCancellationRequested || c.RequestAborted.IsCancellationRequested) { }
    }
    Task heartbeats = Task.CompletedTask;
    try
    {
        await Emit("status", new { message = "Preparing context and waiting for the model..." });
        heartbeats = HeartbeatsAsync();
        string reply;
        if (message.StartsWith("/agent ", StringComparison.OrdinalIgnoreCase))
        {
            // The run owns its token, not the SSE request. Closing the phone does not cancel it.
            var run = await chatAgentRunner.StartAsync(id, message[7..]);
            reply = run is null ? "Agent already working." : "Agent is working in the background.";
        }
        else
            reply = await agentChat.SendAsync(id, message, input.AttachmentId,
                delta => Emit("delta", new { text = delta }), c.RequestAborted);
        await Emit("done", new { reply, sessionId = id });
    }
    catch (OperationCanceledException) when (c.RequestAborted.IsCancellationRequested) { /* client disconnected */ }
    catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or InvalidOperationException or
        HttpRequestException or IOException or System.Text.Json.JsonException or NotSupportedException)
    {
        LogChatError("stream", ex);
        // No secrets, OAuth tokens, file paths or upstream error bodies in the mobile response.
        if (!c.RequestAborted.IsCancellationRequested)
        {
            string userMessage = ex switch
            {
                HttpRequestException http when http.StatusCode is { } status =>
                    $"AI provider returned HTTP {(int)status}. Check host configuration and logs.",
                NotSupportedException => "This chat provider currently supports text-only messages.",
                ArgumentException a when a.Message.Contains("Ghost prompt budget", StringComparison.Ordinal) =>
                    "This message exceeds Ghost's configured context budget. Shorten the message or adjust the Relay setting.",
                _ => "Chat request failed. Check the selected provider and server logs."
            };
            await Emit("error", new { message = userMessage });
        }
    }
    finally
    {
        await heartbeatStop.CancelAsync();
        try { await heartbeats; }
        catch (OperationCanceledException) when (c.RequestAborted.IsCancellationRequested) { }
    }
});

// Background chat agents work independently of the phone HTTP connection.
// No Missions, Resume, blocked state or repetition guard. The owner can stop an active run.
app.MapPost("/api/chat/sessions/{id}/agent", async Task<IResult> (HttpContext c, string id, AgentChatInput input) =>
{
    if (!ChatOperator(c)) return Results.Unauthorized();
    if (agentChat.Get(id) is null) return Results.NotFound();
    if (!agentChat.IsLoggedIn || !agentBridge.Available)
        return Results.Problem("Chat provider or Worker is unavailable.", statusCode: 503);
    string goal = (input.Message ?? "").Trim();
    if (goal.Length is < 3 or > 6000) return Results.BadRequest("Agent request must contain 3–6,000 characters.");
    ChatAgentRunView? run = await chatAgentRunner.StartAsync(id, goal);
    return run is null ? Results.Conflict("An agent is already working in this conversation.") :
        Results.Accepted($"/api/chat/sessions/{id}/agent", run);
});
app.MapGet("/api/chat/sessions/{id}/agent", (HttpContext c, string id) =>
    !ChatOperator(c) ? Results.Unauthorized() :
    agentChat.Get(id) is null ? Results.NotFound() :
    chatAgentRunner.Get(id) is { } run ? Results.Ok(run) : Results.Ok(new { status = "idle", latest = "No agent activity in this chat." }));
app.MapPost("/api/chat/sessions/{id}/agent/stop", (HttpContext c, string id) =>
    !ChatOperator(c) ? Results.Unauthorized() :
    chatAgentRunner.Stop(id) is { } run ? Results.Ok(run) : Results.NotFound());

// Media stays outside wwwroot. Operators explicitly upload; the server does NOT auto-send to AI.
app.MapPost("/api/attachments", async Task<IResult> (HttpContext c) =>
{
    if (!Operator(c)) return Results.Unauthorized();
    if (!c.Request.HasFormContentType) return Results.BadRequest("Use multipart/form-data com campo file.");
    try
    {
        var form = await c.Request.ReadFormAsync();
        var file = form.Files.GetFile("file");
        if (file is null) return Results.BadRequest("Required file field is missing.");
        var item = await uploads.SaveAsync(file, c.RequestAborted);
        return Results.Created($"/api/attachments/{item.Id}", item);
    }
    catch (InvalidDataException ex) { return Results.BadRequest(ex.Message); }
    catch (IOException ex) { return Results.Problem(ex.Message, statusCode: 507); }
});
app.MapGet("/api/attachments", (HttpContext c) =>
    !Operator(c) ? Results.Unauthorized() : Results.Ok(uploads.List()));
app.MapGet("/api/attachments/{id}", IResult (HttpContext c, string id) =>
{
    if (!Operator(c)) return Results.Unauthorized();
    var item = uploads.Find(id);
    return item is null ? Results.NotFound() : Results.Ok(item);
});
app.MapGet("/api/attachments/{id}/file", IResult (HttpContext c, string id) =>
{
    if (!Operator(c)) return Results.Unauthorized();
    var item = uploads.Find(id);
    return item is null ? Results.NotFound() : Results.File(uploads.FilePath(item),
        "application/octet-stream", fileDownloadName: item.FileName, enableRangeProcessing: false);
});
app.MapDelete("/api/attachments/{id}", IResult (HttpContext c, string id) =>
{
    if (!Operator(c)) return Results.Unauthorized();
    return uploads.Delete(id) ? Results.NoContent() : Results.NotFound();
});

app.MapGet("/api/health", () => Results.Ok(new { status = "ok", version = "1.3.5-native-agent-preview" }));
string bind = Environment.GetEnvironmentVariable("NATIVO_RELAY_BIND") ?? "http://127.0.0.1:6060";
if (!bind.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) &&
    !bind.StartsWith("https://", StringComparison.Ordinal))
{
    Console.Error.WriteLine("Invalid bind address. Use loopback HTTP or HTTPS configured in Kestrel.");
    return;
}
Console.WriteLine($"NativoRelay.Server at {bind} (protect with private HTTPS/Tailscale Serve). This service does not execute shell commands on the relay host.");
await app.RunAsync(bind);

sealed record ChatTurnInput(string? Message, string? AttachmentId);
sealed record AgentChatInput(string? Message);
sealed record NewJob(string Device, string Action, JsonElement Args);
sealed record WorkerPoll(string Device, string? Platform);
sealed record WorkerHeartbeat(string Device, string Id);
sealed record JobReport(string Id, string Device, bool Success, string? Result);
sealed record WorkerInfo(string Id, string Platform, DateTimeOffset LastSeenUtc);
static class RelayActions
{
    public static readonly HashSet<string> Allowed = new(StringComparer.Ordinal)
    {
        "system.info", "gpu.info", "projects.list", "browser.open", "browser.read",
        "browser.click", "browser.fill", "browser.screenshot", "shell.run",
        "process.start", "process.status", "process.stop",
        "workspace.list", "workspace.read", "workspace.write", "workspace.build"
    };
}
sealed class RelayJob(string id, string device, string action, JsonElement args)
{
    public string Id { get; } = id;
    public string Device { get; } = device;
    public string Action { get; } = action;
    public JsonElement Args { get; } = args;
    public string Status { get; set; } = "queued";
    public bool? Success { get; set; }
    public string? Result { get; set; }
    public DateTimeOffset CreatedUtc { get; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedUtc { get; set; }
    public DateTimeOffset LastHeartbeatUtc { get; set; } = DateTimeOffset.UtcNow;
}
sealed class RelayState
{
    public ConcurrentDictionary<string, RelayJob> Jobs { get; } = new();
    public ConcurrentDictionary<string, ConcurrentQueue<RelayJob>> Queues { get; } = new();
    public ConcurrentDictionary<string, WorkerInfo> Devices { get; } = new();
}


