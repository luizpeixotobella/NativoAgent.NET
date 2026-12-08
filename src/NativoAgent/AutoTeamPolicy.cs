namespace NativoAgent;

/// <summary>
/// Predictable, budget-aware heuristic for analytical tasks. It never grants new tools or permissions.
/// Executable requests stay with the main agent: team workers are currently text-only.
/// </summary>
public static class AutoTeamPolicy
{
    public static bool ShouldUseTeam(string input)
    {
        string mode = Environment.GetEnvironmentVariable("NATIVO_TEAM_MODE") ?? "auto";
        if (!mode.Equals("auto", StringComparison.OrdinalIgnoreCase)) return false;
        if (input.Length < 90 || input.StartsWith('/')) return false;
        string text = input.ToLowerInvariant();
        string[] execution = { "install", "execute", "run", "launch", "start", "open the vm", "delete",
            "remove", "format", "compile", "build", "deploy" };
        if (execution.Any(text.Contains)) return false;
        string[] analysis = { "plan", "research", "analyze", "analyse", "review", "evaluate",
            "architecture", "proposal", "roadmap", "comparison", "compare" };
        string[] complexity = { "project", "steps", "alternatives", "risks", "solution", "strategy", "code",
            "system", "architecture", "implementation", "documentation", "tests", "plan" };
        return analysis.Any(text.Contains) && complexity.Any(text.Contains);
    }
}
