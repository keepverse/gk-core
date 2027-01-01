#!/usr/bin/env python3
"""Run the boundary guards. Every selected guard runs, then the exit code says whether any failed.

    python scripts/run_guards.py --ci-range BASE..HEAD --repo-range gk-data=BASE..HEAD
    python scripts/run_guards.py --only dal

Without a range the two history guards look at the working tree. A guard belongs here only when it
protects player data, determinism or a layer boundary that the compiler cannot hold.
"""
from __future__ import annotations

import argparse
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent / "lib"))
from keepverse_roots import RootNotFound, content_root, fusion_root  # noqa: E402

CORE = Path(__file__).resolve().parent.parent
EXIT_REFUSED = 64
TIMEOUT = 900


@dataclass(frozen=True)
class Guard:
    script: str
    owner: str = "gk-core"      # the repository that holds the script
    history_of: str = ""        # the repository whose commit range it checks
    tier: str = "ci"


GUARDS = {
    "actor-hub": Guard("guard-actor-hub.py"),
    "clock-seam": Guard("guard-clock-seam.py"),
    "dal": Guard("guard-dal.py"),
    "funnel-delta": Guard("guard-funnel-delta.py", owner="gk-fusion"),
    "generated-seed": Guard("guard-generated-seed.py", history_of="gk-data"),
    "overflow": Guard("audit-overflow.py"),
    "power": Guard("guard-power.py"),
    "repo-boundary": Guard("guard-repo-boundary.py"),
    "secondary-no-unity": Guard("guard-secondary-no-unity.py"),
    "single-writer": Guard("guard-single-writer.py", owner="gk-fusion"),
    "tuning-immutability": Guard("guard-tuning-immutability.py", history_of="gk-core"),
    # Needs a game install, so the deploy tool runs it, never CI.
    "game-profile": Guard("guard-game-profile.py", owner="gk-fusion", tier="local"),
}


def command(guard: Guard, ranges: dict[str, str], local_args: list[str]) -> tuple[list[str], Path]:
    root = CORE if guard.owner == "gk-core" else fusion_root(CORE)
    argv = [sys.executable, str(root / "scripts" / guard.script), *local_args]
    if guard.history_of:
        if guard.history_of == "gk-data":
            argv += ["--root", str(content_root(CORE))]
        if guard.history_of in ranges:
            argv += ["--range", ranges[guard.history_of]]
    return argv, root


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Run the boundary guards.")
    parser.add_argument("--tier", choices=("ci", "local"), default="ci")
    parser.add_argument("--only", action="append", default=[], choices=sorted(GUARDS), metavar="ID")
    parser.add_argument("--ci-range", default="", help="BASE..HEAD of gk-core")
    parser.add_argument("--repo-range", action="append", default=[], metavar="REPO=BASE..HEAD")
    parser.add_argument("--local-arg", action="append", default=[], metavar="ID:KEY=VALUE")
    args = parser.parse_args(argv)

    ranges = dict(entry.split("=", 1) for entry in args.repo_range)
    if args.ci_range:
        ranges["gk-core"] = args.ci_range

    failed = []
    for guard_id in args.only or [i for i, g in GUARDS.items() if g.tier == args.tier]:
        local = [f"--{entry.split(':', 1)[1]}" for entry in args.local_arg
                 if entry.startswith(guard_id + ":")]
        try:
            argv_, cwd = command(GUARDS[guard_id], ranges, local)
            code = subprocess.run(argv_, cwd=cwd, timeout=TIMEOUT).returncode
        except (RootNotFound, OSError, subprocess.TimeoutExpired) as exc:
            print(f"{guard_id}: could not run: {exc}", file=sys.stderr)
            code = EXIT_REFUSED
        print(f"== {guard_id}: {'ok' if code == 0 else f'FAILED (exit {code})'}", flush=True)
        if code:
            failed.append(guard_id)

    print(f"failed: {', '.join(failed)}" if failed else "all guards ok")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
