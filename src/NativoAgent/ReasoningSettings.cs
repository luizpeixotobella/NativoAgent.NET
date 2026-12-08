namespace NativoAgent;

/// <summary>Provider-neutral reasoning effort settings. Auto omits the optional API field.</summary>
public static class ReasoningSettings
{
    private static readonly HashSet<string> Valid = new(StringComparer.OrdinalIgnoreCase)
    { "auto", "none", "minimal", "low", "medium", "high", "xhigh", "max" };

    public static string Normalize(string? input)
    {
        string value = string.IsNullOrWhiteSpace(input) ? "auto" : input.Trim().ToLowerInvariant();
        return Valid.Contains(value) ? value : throw new ArgumentException(
            $"Invalid reasoning effort '{input}'. Choose auto, none, minimal, low, medium, high, xhigh or max.");
    }

    /// <summary>Apply the Chat Completions API wire field only for explicit reasoning settings.</summary>
    public static void ApplyToChat(IDictionary<string, object?> body, string effort)
    {
        string normalized = Normalize(effort);
        if (normalized == "auto") body.Remove("reasoning_effort");
        else body["reasoning_effort"] = normalized;
    }

    /// <summary>Apply the Responses API reasoning object only for explicit settings.</summary>
    public static void ApplyToResponses(IDictionary<string, object?> body, string effort)
    {
        string normalized = Normalize(effort);
        if (normalized == "auto") body.Remove("reasoning");
        else body["reasoning"] = new { effort = normalized };
    }

    // Some OpenAI-compatible endpoints do not support this parameter.
    // Never place 'think step by step' instructions in the system prompt as a substitute.
    public static bool IsUnsupportedParameter(string responseBody, string parameter) =>
        responseBody.Contains(parameter, StringComparison.OrdinalIgnoreCase) &&
        (responseBody.Contains("unsupported", StringComparison.OrdinalIgnoreCase) ||
         responseBody.Contains("unknown", StringComparison.OrdinalIgnoreCase) ||
         responseBody.Contains("unrecognized", StringComparison.OrdinalIgnoreCase) ||
         responseBody.Contains("not permitted", StringComparison.OrdinalIgnoreCase) ||
         responseBody.Contains("not allowed", StringComparison.OrdinalIgnoreCase) ||
         responseBody.Contains("invalid", StringComparison.OrdinalIgnoreCase) ||
         responseBody.Contains("extra_forbidden", StringComparison.OrdinalIgnoreCase));
}
