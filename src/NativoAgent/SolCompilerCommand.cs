using System.ComponentModel;
using System.Diagnostics;

namespace NativoAgent;

internal static class SolCompilerCommand
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 6 || args[1] != "compile")
            throw new ArgumentException("Usage: nativoagent sol compile <python> <solc.py> <source> <new-output>");

        // Explicit, trusted local toolchain selected by the operator. This path never
        // initializes a provider or exposes the compiler to the agent's tool API.
        string python = Path.GetFullPath(args[2]);
        string compiler = Path.GetFullPath(args[3]);
        string source = Path.GetFullPath(args[4]);
        string output = Path.GetFullPath(args[5]);
        if (!File.Exists(python) || !File.Exists(compiler) || !File.Exists(source))
            throw new ArgumentException("The Python executable, trusted Sol compiler and source must exist.");
        if (Path.GetFileName(compiler) != "solc.py")
            throw new ArgumentException("Select the trusted Aurora compiler named solc.py.");
        if (Path.Exists(output)) throw new IOException("Sol output already exists.");
        string parent = Path.GetDirectoryName(output) ?? throw new IOException("Invalid output path.");
        if (!Directory.Exists(parent)) throw new IOException("Sol output directory does not exist.");

        // Stage on the destination volume. A rejected program cannot leave a final
        // output, and File.Move without overwrite also protects against a race.
        string staging = Path.Combine(parent, $".nativo-sol-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        string ir = Path.Combine(staging, "module.ll");
        try
        {
            var start = new ProcessStartInfo(python) { UseShellExecute = false };
            foreach (var argument in new[] { "-I", "-B", compiler, source, "-o", ir })
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start Python.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync();
                throw new InvalidOperationException("Sol compiler exceeded 15 seconds.");
            }
            if (process.ExitCode != 0) return process.ExitCode;
            if (!File.Exists(ir)) throw new IOException("Sol compiler did not produce LLVM IR.");
            File.Move(ir, output);
            return 0;
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException("Could not run the selected Sol toolchain.", ex);
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }
}
