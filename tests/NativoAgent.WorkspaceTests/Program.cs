using NativoAgent;

string temp = Path.Combine(Path.GetTempPath(), "NativoAgent-Test-" + Guid.NewGuid().ToString("N"));
string path = Path.Combine(temp, "workspace");
string other = Path.Combine(temp, "existing-openclaw-workspace");
string? previous = Environment.GetEnvironmentVariable("NATIVO_WORKSPACE");
try
{
    Environment.SetEnvironmentVariable("NATIVO_WORKSPACE", path);
    var store = new WorkspaceStore();
    Check(File.Exists(Path.Combine(path, "AGENTS.md")), "AGENTS.md was not created");
    Check(store.Read("IDENTITY.md").Contains("Agent", StringComparison.Ordinal), "Identity missing");
    Check(!File.Exists(Path.Combine(path, "MEMORY.md")), "MEMORY.md should not be created empty");
    store.Remember("I prefer C# for agent projects.", durable: true);
    store.Remember("Check the Windows build.", durable: false);
    Check(store.Read("MEMORY.md").Contains("I prefer C#", StringComparison.Ordinal), "Durable memory missing");
    Check(store.Find("build").Count > 0, "Memory search missing");
    Check(store.HasDailyNotes(), "Daily notes missing");
    Check(store.DreamMaterial().Contains("Check the Windows build", StringComparison.Ordinal), "Dream input missing");
    File.WriteAllText(Path.Combine(path, "memory", $"{DateTime.Today:yyyy-MM-dd}-session.md"), "Session note with a slug.\n");
    Check(store.Context().Contains("Session note with a slug", StringComparison.Ordinal), "Slugged OpenClaw daily note not loaded");
    store.SaveDream("## Summary\nExperimental test note.");
    Check(store.Read("DREAMS.md").Contains("Experimental test note", StringComparison.Ordinal), "Dream report missing");
    Directory.CreateDirectory(other);
    File.WriteAllText(Path.Combine(other, "IDENTITY.md"), "# Existing Agent Identity\n");
    File.WriteAllText(Path.Combine(other, "AGENTS.md"), "# Original instructions\n");
    store.Use(other);
    Check(store.Read("IDENTITY.md").Contains("Existing Agent Identity", StringComparison.Ordinal), "An existing identity was overwritten");
    Check(store.Read("AGENTS.md").Contains("Original instructions", StringComparison.Ordinal), "Existing instructions overwritten");
    Check(!File.Exists(Path.Combine(other, "SOUL.md")), "Should not seed a pre-existing workspace");
    File.WriteAllText(Path.Combine(other, "HEARTBEAT.md"), "# Heartbeat\n- [ ] Check pending items\n- [x] Already resolved\n");
    Check(store.HeartbeatTasks().Contains("Check pending items", StringComparison.Ordinal), "Heartbeat task missing");
    Check(!store.HeartbeatTasks().Contains("Already resolved", StringComparison.Ordinal), "Completed heartbeat task included");
    string skillFolder = Path.Combine(other, "skills", "example-skill");
    Directory.CreateDirectory(skillFolder);
    File.WriteAllText(Path.Combine(skillFolder, "SKILL.md"), "---\nname: example-skill\ndescription: OpenClaw-compatible example\n---\n\nSteps for testing.\n");
    var skills = new SkillCatalog(store);
    Check(skills.Find("example-skill") is not null, "OpenClaw skill was not discovered");
    Check(skills.Summary().Contains("example-skill", StringComparison.Ordinal), "Skill prompt summary missing");
    Check(SkillCatalog.Instructions(skills.Find("example-skill")!).Contains("Steps for testing.", StringComparison.Ordinal), "Skill body missing");
    Console.WriteLine("OK: workspace and skill smoke tests passed.");
}
finally
{
    Environment.SetEnvironmentVariable("NATIVO_WORKSPACE", previous);
    try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); }
    catch (IOException) { /* temporary test */ }
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
