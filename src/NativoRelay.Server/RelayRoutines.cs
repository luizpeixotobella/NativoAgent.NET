using NativoAgent;

internal sealed class RelayRoutines(RelayChatService chat, ILogger<RelayRoutines> log) : BackgroundService
{
    private static bool Enabled(string name) => (Environment.GetEnvironmentVariable(name) ?? "on")
        .Trim().ToLowerInvariant() is "on" or "true" or "1";

    private readonly bool heartbeat = Enabled("NATIVO_RELAY_HEARTBEAT");
    private readonly bool dreaming = Enabled("NATIVO_RELAY_DREAMING");
    public object Status => new { heartbeat, dreaming };

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        log.LogInformation("Relay heartbeat enabled: {Heartbeat}; dreaming enabled: {Dreaming}", heartbeat, dreaming);
        return Task.WhenAll(
            heartbeat ? ScheduleAsync("heartbeat", TimeSpan.FromMinutes(30), _ =>
            {
                log.LogInformation("Heartbeat: {Count} open items (up to 20)", chat.OpenHeartbeatItems());
                return Task.CompletedTask;
            }, stoppingToken) : Task.CompletedTask,
            dreaming ? ScheduleAsync("dreaming", TimeSpan.FromDays(1), async ct =>
            {
                if (await chat.DreamAsync(ct)) log.LogInformation("Reflection appended to DREAMS.md");
            }, stoppingToken) : Task.CompletedTask);
    }

    private async Task ScheduleAsync(string name, TimeSpan period, Func<CancellationToken, Task> run, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(period);
        while (await timer.WaitForNextTickAsync(ct))
        {
            try { await run(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogWarning("Relay {Name} failed ({Type}); will retry next interval", name, ex.GetType().Name);
            }
        }
    }
}
