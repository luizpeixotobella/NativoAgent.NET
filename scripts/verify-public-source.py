#!/usr/bin/env python3
"""Fail CI when private hostnames, usernames, or likely credentials enter the public source tree."""
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[1]
BANNED = [
    re.compile(r"C:\\Users\\[^\\]+", re.I),
    re.compile(r"/home/(?!example\b|user\b)[a-z0-9_.-]+/", re.I),
    re.compile(r"\b(?:ip-\d+-\d+-\d+-\d+\.tail[a-z0-9.-]+)\b", re.I),
    re.compile(r"(?i)\b(?:api_key|access_token|refresh_token)\s*[:=]\s*['\"][A-Za-z0-9_\-]{36,}['\"]"),
]
SUFFIXES = {".cs", ".xaml", ".md", ".json", ".html", ".js", ".sh", ".ps1", ".py", ".example", ".yml", ".yaml", ".appxmanifest"}
findings = []
for file in ROOT.rglob("*"):
    if not file.is_file() or file == Path(__file__) or file.suffix.lower() not in SUFFIXES:
        continue
    if any(x in file.parts for x in ("bin", "obj", ".git")):
        continue
    text = file.read_text(encoding="utf-8", errors="ignore")
    for rule in BANNED:
        if match := rule.search(text):
            findings.append(f"{file.relative_to(ROOT)}: possible private data ({rule.pattern[:45]})")
if findings:
    print("\n".join(findings))
    raise SystemExit(1)
print("Public-source screening passed (heuristic only; manual review is still required).")
