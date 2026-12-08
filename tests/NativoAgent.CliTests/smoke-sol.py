"""Run the real NativoAgent CLI against a trusted Aurora solc.py and fixture."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile


def check(condition, message):
    if not condition:
        raise RuntimeError(message)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("agent_dll", type=Path)
    parser.add_argument("sol_directory", type=Path)
    args = parser.parse_args()
    compiler = args.sol_directory.resolve() / "solc.py"
    fixture = compiler.with_name("workbench.sol")
    agent = ["dotnet", str(args.agent_dll.resolve()), "sol"]
    compile_args = agent + ["compile", sys.executable, str(compiler)]

    def run(command, expected_code, diagnostic=None):
        result = subprocess.run(command, capture_output=True, timeout=30)
        check(result.returncode == expected_code,
              f"Expected exit {expected_code}, got {result.returncode}: {result.stderr!r}")
        if diagnostic is not None:
            check(diagnostic in result.stderr, f"Missing diagnostic: {result.stderr!r}")

    with tempfile.TemporaryDirectory(prefix="nativo sol smoke ") as directory:
        directory = Path(directory)
        source = directory / "workbench input.sol"
        source.write_bytes(fixture.read_bytes())
        output = directory / "workbench output.ll"
        direct = directory / "direct output.ll"
        run([sys.executable, "-I", "-B", str(compiler), str(source), "-o", str(direct)], 0)
        run(compile_args + [str(source), str(output)], 0)
        ir = output.read_bytes()
        check(ir == direct.read_bytes(), "Agent IR diverges from the canonical compiler")
        check(b'target triple = "i386-unknown-none-elf"\n' in ir, "Wrong Aurora target")
        check(f"  ret i32 {0x4e45504f}\n".encode() in ir, "Wrong OPEN value")

        run(compile_args + [str(source), str(output)], 1, b"already exists")
        check(output.read_bytes() == ir, "Existing output was overwritten")
        bad_output = directory / "rejected.ll"
        for invalid, diagnostic in [("return 1;", b"esperado:"),
                                    ("fn main() -> u32 { return 4294967296; }", b"intervalo")]:
            source.write_text(invalid, encoding="utf-8")
            run(compile_args + [str(source), str(bad_output)], 1, diagnostic)
            check(not bad_output.exists(), "Rejected source produced output")
        run(agent + ["compile"], 1, b"Usage: nativoagent sol compile")
        check(not list(directory.glob(".nativo-sol-*")), "Staging directory was not removed")
    print("OK: Aurora IR, invalid syntax, u32 overflow, no overwrite, usage and cleanup.")


if __name__ == "__main__":
    main()
