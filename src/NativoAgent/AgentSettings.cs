namespace NativoAgent;

internal sealed record AgentSettings(
    string ApiUrl,
    string Model,
    string? ApiKey,
    bool RequireApproval,
    int CommandTimeoutSeconds,
    int MaxToolCallsPerTurn,
    int MaxAutoContinueRounds,
    int MaxOutputCharacters,
    string ReasoningEffort)
{
    public static AgentSettings FromEnvironment()
    {
        static int IntSetting(string name, int fallback, int min, int max)
        {
            string? raw = Environment.GetEnvironmentVariable(name);
            return int.TryParse(raw, out int value) ? Math.Clamp(value, min, max) : fallback;
        }

        string? approval = Environment.GetEnvironmentVariable("NATIVO_APPROVAL");
        bool requireApproval = !string.Equals(approval, "off", StringComparison.OrdinalIgnoreCase);

        return new AgentSettings(
            ApiUrl: Environment.GetEnvironmentVariable("NATIVO_API_URL") ?? "https://api.openai.com/v1/chat/completions",
            Model: Environment.GetEnvironmentVariable("NATIVO_MODEL") ?? "gpt-4.1-mini",
            ApiKey: Environment.GetEnvironmentVariable("NATIVO_API_KEY")
                ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY"),
            RequireApproval: requireApproval,
            CommandTimeoutSeconds: IntSetting("NATIVO_TIMEOUT", 60, 1, 300),
            MaxToolCallsPerTurn: IntSetting("NATIVO_MAX_TOOLS", 20, 1, 100),
            MaxAutoContinueRounds: IntSetting("NATIVO_AUTO_CONTINUE_ROUNDS", 2, 1, 5),
            MaxOutputCharacters: IntSetting("NATIVO_MAX_OUTPUT", 12000, 1000, 100000),
            ReasoningEffort: ReasoningSettings.Normalize(Environment.GetEnvironmentVariable("NATIVO_REASONING_EFFORT")));
    }
}
