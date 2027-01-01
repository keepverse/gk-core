#!/usr/bin/env python3
"""Run test projects without their slow categories.

    python scripts/test_fast.py --project tests/FusionRpg.Core.Items.Tests
    python scripts/test_fast.py --all-default      # every test project except the slow suites

Every project runs even after one fails. CI runs everything unfiltered.
"""
from __future__ import annotations

import argparse
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent

# DiskSemantics needs real files, Heavy takes 20 s or more, ContentVerdict judges the live corpus.
# test_sharded.py reads this line, and Directory.Build.props repeats it for a bare `dotnet test`.
FILTER = "Category!=DiskSemantics&Category!=Heavy&Category!=ContentVerdict"


def default_projects(root: Path) -> list[str]:
    return sorted(p.relative_to(root).as_posix() for p in root.glob("tests/*/*.Tests.csproj")
                  if not p.stem.endswith("Slow.Tests"))


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Run test projects without their slow categories.")
    scope = parser.add_mutually_exclusive_group(required=True)
    scope.add_argument("--project", action="append", metavar="PATH",
                       help="a test project or its directory; repeatable")
    scope.add_argument("--all-default", action="store_true", help="every project except *Slow.Tests")
    parser.add_argument("--configuration", default="Release")
    parser.add_argument("--timeout", type=int, default=1800, help="seconds per project")
    args = parser.parse_args(argv)

    failed = []
    for project in args.project or default_projects(ROOT):
        try:
            code = subprocess.run(
                ["dotnet", "test", project, "-c", args.configuration, "--verbosity", "minimal",
                 "--filter", FILTER, "--blame-hang", "--blame-hang-timeout", "15min"],
                cwd=ROOT, timeout=args.timeout).returncode
        except subprocess.TimeoutExpired:
            print(f"{project}: no result after {args.timeout}s", file=sys.stderr)
            code = 1
        if code:
            failed.append(project)
    if failed:
        print("failed:\n  " + "\n  ".join(failed), file=sys.stderr)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
