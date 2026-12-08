using System.Text;
using System.Text.RegularExpressions;

namespace NativoAgent;

internal sealed record SkillCard(string Name, string Description, string FullPath, bool ModelInvocable, bool UserInvocable);

/// <summary>Read-only inventory of AgentSkills/OpenClaw SKILL.md files; scripts are never executed by discovery.</summary>
internal sealed class SkillCatalog
{
    private readonly WorkspaceStore _workspace;
    private static readonly Regex SkillName = new("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    public SkillCatalog(WorkspaceStore workspace) => _workspace = workspace;

    public IReadOnlyList<SkillCard> List()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new List<string>
        {
            Path.Combine(_workspace.Root, "skills"),
            Path.Combine(_workspace.Root, ".agents", "skills"),
            Path.Combine(home, ".agents", "skills"),
            Path.Combine(home, ".openclaw", "skills")
        };
        // Learned OpenClaw skills can live under per-agent workshop directories.
        string agentBase = Path.Combine(home, ".openclaw", "agents");
        if (Directory.Exists(agentBase))
        {
            foreach (string agent in Directory.EnumerateDirectories(agentBase).OrderBy(x => x, StringComparer.Ordinal))
                if (new DirectoryInfo(agent).LinkTarget is null)
                    roots.Add(Path.Combine(agent, "agent", "workshop-skills"));
        }
        string? extra = Environment.GetEnvironmentVariable("NATIVO_SKILLS_EXTRA_DIRS");
        if (!string.IsNullOrWhiteSpace(extra)) roots.AddRange(extra.Split(Path.PathSeparator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        var unique = new Dictionary<string, SkillCard>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (!Directory.Exists(root) || new DirectoryInfo(root).LinkTarget is not null) continue;
            Walk(root, 0, unique);
        }
        return unique.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void Walk(string directory, int depth, Dictionary<string, SkillCard> unique)
    {
        if (depth > 6) return;
        string file = Path.Combine(directory, "SKILL.md");
        if (File.Exists(file) && new FileInfo(file).LinkTarget is null)
        {
            try
            {
                if (new FileInfo(file).Length > 256 * 1024) return;
                string text = File.ReadAllText(file);
                var info = Header(text);
                string name = info.GetValueOrDefault("name", Path.GetFileName(directory) ?? "skill").Trim();
                if (!SkillName.IsMatch(name) || unique.ContainsKey(name)) return;
                string description = info.GetValueOrDefault("description", "No description");
                if (description.Length > 160) description = description[..160];
                bool model = !string.Equals(info.GetValueOrDefault("disable-model-invocation"), "true", StringComparison.OrdinalIgnoreCase);
                bool user = !string.Equals(info.GetValueOrDefault("user-invocable"), "false", StringComparison.OrdinalIgnoreCase);
                unique.Add(name, new SkillCard(name, description, file, model, user));
            }
            catch (IOException) { /* Directory may be concurrently updated by OpenClaw. */ }
            catch (UnauthorizedAccessException) { }
            return;
        }
        try
        {
            foreach (string child in Directory.EnumerateDirectories(directory))
                if (new DirectoryInfo(child).LinkTarget is null) Walk(child, depth + 1, unique);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static Dictionary<string, string> Header(string markdown)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var sr = new StringReader(markdown);
        if (sr.ReadLine()?.Trim() != "---") return fields;
        string? line;
        while ((line = sr.ReadLine()) is not null && line.Trim() != "---")
        {
            // Intentionally only flat YAML keys; no code/metadata evaluation.
            var match = Regex.Match(line, "^([a-zA-Z][a-zA-Z0-9-]*):\\s*(.*)$");
            if (!match.Success) continue;
            string raw = match.Groups[2].Value.Trim();
            if (raw.Length >= 2 && (raw[0] == '\'' && raw[^1] == '\'' || raw[0] == '"' && raw[^1] == '"')) raw = raw[1..^1];
            fields[match.Groups[1].Value] = raw;
        }
        return fields;
    }

    public string Summary()
    {
        var entries = List().Where(s => s.ModelInvocable).Take(18);
        return "\nAvailable skills (instructions, not automatically executable tools):\n" +
            string.Join("\n", entries.Select(s => $"- {s.Name}: {s.Description}")) +
            "\nTo apply a skill, use /skill use <name> <task>; never run SKILL.md commands without authorization.\n";
    }

    public SkillCard? Find(string name) => List().FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    public static string Instructions(SkillCard card)
    {
        string content = File.ReadAllText(card.FullPath);
        if (content.Length > 16000) content = content[..16000] + "\n[truncated]";
        return content.Replace("{baseDir}", Path.GetDirectoryName(card.FullPath), StringComparison.Ordinal);
    }

    public static string SaveDraft(string name, string description, string instructions)
    {
        if (!SkillName.IsMatch(name)) throw new ArgumentException("Name: only a-z, 0-9 and hyphens, up to 64 characters.");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string baseDir = Path.Combine(home, ".nativoagent", "skill-drafts", name);
        Directory.CreateDirectory(baseDir);
        string file = Path.Combine(baseDir, "SKILL.md");
        if (File.Exists(file)) throw new InvalidOperationException("Draft already exists; review it or choose another name.");
        description = description.Replace('\r', ' ').Replace('\n', ' ').Trim();
        string content = $"---\nname: {name}\ndescription: {description[..Math.Min(description.Length, 150)]}\n---\n\n" + instructions.Trim() + "\n";
        File.WriteAllText(file, content, new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(baseDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        return file;
    }
}
