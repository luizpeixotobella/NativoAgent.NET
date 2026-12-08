using System.Text.Json;

string root = Path.Combine(Path.GetTempPath(), "nativo-agent-workspace-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    async Task<string> Run(string action, object args, bool allow = true) =>
        await ScopedWorkspace.ExecuteAsync(action, JsonSerializer.SerializeToElement(args), root,
            (_, _) => Task.FromResult(allow), CancellationToken.None, Path.Combine(root, "test-backups"));
    // SolOS uses linker scripts, device trees, Kconfig and extensionless source files.
    foreach (string filename in new[] { "Kconfig", "linker.ld", "board.dts", "startup.S", "config.def", ".editorconfig" })
    {
        string write = await Run("workspace.write", new { path = filename, content = "ágio" });
        Check(write.StartsWith("Wrote"), "Text filename was rejected: " + filename + ": " + write);
        Check(await Run("workspace.read", new { path = filename }) == "ágio", "Text read failed: " + filename);
    }
    File.WriteAllBytes(Path.Combine(root, "opaque.custom"), new byte[] { 0xff, 0x00, 0x12 });
    Check((await Run("workspace.read", new { path = "opaque.custom" })).StartsWith("[error]"), "Binary read accepted.");
    Check((await Run("workspace.write", new { path = "opaque.custom", content = "text" })).StartsWith("[error]"), "Binary overwrite accepted.");
    Check(await Run("workspace.read", new { path = "Kconfig" }) == "ágio", "A failed read stopped the next operation.");
    string rejected = await Run("workspace.read", new { path = "../outside.cs" });
    Check(rejected.StartsWith("[error]"), "Traversal should be denied.");
    rejected = await Run("workspace.read", new { path = ".env" });
    Check(rejected.StartsWith("[error]"), "Secrets should be denied.");
    rejected = await Run("workspace.write", new { path = "part.cs", content = "old" }, allow: false);
    Check(rejected.StartsWith("[denied]"), "Write approval must be enforced.");
    Check(!File.Exists(Path.Combine(root, "part.cs")), "Denied write modified files.");
    string created = await Run("workspace.write", new { path = "part.cs", content = "old" });
    Check(created.StartsWith("Wrote"), "Could not create test file.");
    string original = await Run("workspace.read", new { path = "part.cs" });
    Check(original == "old", "Read did not return file bytes.");
    string replaced = await Run("workspace.write", new { path = "part.cs", content = "new" });
    Check(replaced.Contains("backed up"), "Existing file was not backed up.");
    Check(File.ReadAllText(Path.Combine(root, "part.cs")) == "new", "File update failed.");
    rejected = await Run("workspace.write", new { path = "unsafe.exe", content = "code" });
    Check(rejected.StartsWith("[error]"), "Executable file creation should be denied.");
    rejected = await Run("workspace.build", new { path = ".", tool = "dotnet-build" }, allow: false);
    Check(rejected.StartsWith("[denied]"), "Build approval must be enforced.");
    Console.WriteLine("OK: scoped Workspace read/write/traversal, backup and approvals.");
}
finally
{
    try { Directory.Delete(root, true); } catch (IOException) { }
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

