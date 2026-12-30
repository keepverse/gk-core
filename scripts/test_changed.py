#!/usr/bin/env python3
"""test_changed — the one command an agent runs after editing code.

It turns "what did I change?" into the correct scoped verification:

    git changes (or explicit --paths)
        -> existing paths + deleted paths
        -> scripts/verify-change.py (path-owned selection, sharding, filters)

WHY THIS EXISTS
---------------
The selection plane is mature (verify-change.py + verification-boundaries.v1.json),
but agents kept hand-rolling loops over every ``*.Tests.csproj`` and paying the full
Data/Guard cost after a few-line edit. The expensive part of the dev loop was not a
missing selector; it was that the selector was not the easiest command to invoke.
This wrapper removes the path collection and session/escape details.

It does NOT reimplement selection, filtering, sharding or test execution. It only
collects paths and forwards to verify-change.py, so the contract stays single-sourced.

Usage:
    python scripts/test_changed.py                      # verify working-tree changes
    python scripts/test_changed.py --plan               # plan only, run nothing
    python scripts/test_changed.py --session <id>       # inside a session fence
    python scripts/test_changed.py --paths src/Foo.cs   # explicit paths
    python scripts/test_changed.py --base origin/main   # committed range vs base
    python scripts/test_changed.py --dry-run            # print the verify-change argv

No changed path is a named refusal (exit 2), never a silent full-suite run.
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
from dataclasses import dataclass, field
from pathlib import Path
from typing import Sequence

HERE = Path(__file__).resolve().parent
DEFAULT_ROOT = HERE.parent
VERIFY_CHANGE = HERE / "verify-change.py"

EXIT_OK = 0
EXIT_REFUSED = 2
EXIT_VERIFY_FAILED = 1


@dataclass
class ChangeSet:
    existing: list[str] = field(default_factory=list)
    deleted: list[str] = field(default_factory=list)

    def is_empty(self) -> bool:
        return not self.existing and not self.deleted


def parse_name_status(lines: Sequence[str]) -> tuple[list[str], list[str]]:
    """Parse ``git diff --name-status`` lines into (existing, deleted) repo-relative paths.

    Rename/copy rows are ``R100\\told\\tnew``: the new path exists, the old path is
    reported as deleted so its old boundary still selects its owner.
    """
    existing: list[str] = []
    deleted: list[str] = []
    for raw in lines:
        line = raw.rstrip("\n")
        if not line.strip():
            continue
        parts = line.split("\t")
        code = parts[0]
        if not code:
            continue
        kind = code[0].upper()
        if kind in ("R", "C") and len(parts) >= 3:
            old_path, new_path = parts[1], parts[2]
            deleted.append(old_path.replace("\\", "/"))
            existing.append(new_path.replace("\\", "/"))
        elif kind == "D" and len(parts) >= 2:
            deleted.append(parts[1].replace("\\", "/"))
        elif len(parts) >= 2:
            # A/M/T/U/X ... the second field is the path.
            existing.append(parts[1].replace("\\", "/"))
    return existing, deleted


def _git(root: Path, *args: str) -> str:
    proc = subprocess.run(
        ["git", *args], cwd=root, capture_output=True, text=True,
        encoding="utf-8", errors="replace", timeout=60,
    )
    if proc.returncode != 0:
        raise RuntimeError(f"git {' '.join(args)} failed ({proc.returncode}): {proc.stderr.strip()}")
    return proc.stdout


def collect_git_changes(root: Path, base: str | None, include_untracked: bool) -> ChangeSet:
    """Collect working-tree changes vs HEAD, or a committed range when base is given."""
    if base:
        out = _git(root, "diff", "--name-status", "-M", f"{base}...HEAD")
        existing, deleted = parse_name_status(out.splitlines())
    else:
        # Staged + unstaged tracked changes against HEAD in one view.
        out = _git(root, "diff", "HEAD", "--name-status", "-M")
        existing, deleted = parse_name_status(out.splitlines())
        if include_untracked:
            untracked = _git(root, "ls-files", "--others", "--exclude-standard")
            existing.extend(p.replace("\\", "/") for p in untracked.splitlines() if p.strip())

    changes = ChangeSet(existing=_dedupe(existing), deleted=_dedupe(deleted))
    return reconcile_existence(root, changes)


def reconcile_existence(root: Path, changes: ChangeSet) -> ChangeSet:
    """Move any 'existing' path missing on disk to deleted (renames/races/parser quirks)."""
    still_exists: list[str] = []
    for rel in changes.existing:
        if (root / rel).exists():
            still_exists.append(rel)
        elif rel not in changes.deleted:
            changes.deleted.append(rel)
    changes.existing = _dedupe(still_exists)
    changes.deleted = _dedupe(changes.deleted)
    return changes


def _dedupe(items: Sequence[str]) -> list[str]:
    seen: set[str] = set()
    out: list[str] = []
    for item in items:
        if item not in seen:
            seen.add(item)
            out.append(item)
    return out


def explicit_changes(paths: Sequence[str], deleted_paths: Sequence[str], root: Path) -> ChangeSet:
    changes = ChangeSet(
        existing=[p.replace("\\", "/") for p in paths],
        deleted=[p.replace("\\", "/") for p in deleted_paths],
    )
    return reconcile_existence(root, changes)


def build_verify_argv(
    root: Path,
    changes: ChangeSet,
    session: str | None,
    plan_only: bool,
    as_json: bool,
    timeout: float,
) -> list[str]:
    argv = [
        sys.executable, str(VERIFY_CHANGE),
        "--root", str(root),
        "--timeout", str(timeout),
    ]
    if changes.existing:
        argv += ["--paths", *changes.existing]
    if changes.deleted:
        argv += ["--deleted-paths", *changes.deleted]
    if session:
        argv += ["--session", session]
    else:
        # Maintainer escape: plan/run without a session fence. Printed by the caller.
        argv += ["--allow-unscoped"]
    if plan_only:
        argv.append("--plan-only")
    if as_json:
        argv += ["--format", "json"]
    return argv


def broad_diff_reason(total: int, max_paths: int, allow_broad: bool) -> str | None:
    """Guard against the shared-worktree failure: a no-arg diff collects every session's WIP.

    Returns a refusal reason when an automatic working-tree collection is too broad to be one
    agent's change, unless the caller explicitly accepted a broad run.
    """
    if allow_broad or total <= max_paths:
        return None
    return (
        f"the working tree has {total} changed paths (> {max_paths}); in a shared multi-session "
        "checkout a no-arg run would verify other sessions' work. Pass --session <id> to fence, "
        "explicit --paths for your change, --base <ref> for a branch range, or --allow-broad to "
        "verify the whole collected diff."
    )


def _print_refusal(code: str, detail: str) -> int:
    print(f"TEST-CHANGED REFUSED [{code}]: {detail}", file=sys.stderr)
    return EXIT_REFUSED


def main(argv: Sequence[str] | None = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--paths", action="append", nargs="+", metavar="PATH",
                    help="explicit changed path(s); skips git collection when given")
    ap.add_argument("--deleted-paths", action="append", nargs="+", metavar="PATH",
                    help="explicit removed path(s)")
    ap.add_argument("--session", help="active session id whose fence contains these paths")
    ap.add_argument("--base", help="git ref for a committed range (base...HEAD)")
    ap.add_argument("--plan", action="store_true", help="plan only; do not run checks")
    ap.add_argument("--json", action="store_true", help="machine-readable verify-change plan")
    ap.add_argument("--timeout", type=float, default=1800.0, help="per-check timeout seconds")
    ap.add_argument("--root", type=Path, default=DEFAULT_ROOT, help="gk-core repository root")
    ap.add_argument("--no-untracked", action="store_true", help="ignore untracked files in git mode")
    ap.add_argument("--max-paths", type=int, default=40,
                    help="refuse an automatic working-tree collection larger than this (shared-tree guard)")
    ap.add_argument("--allow-broad", action="store_true", help="accept a larger automatic collection")
    ap.add_argument("--dry-run", action="store_true", help="print the verify-change command and exit")
    args = ap.parse_args(argv)

    root = args.root.resolve()
    if not (root / "scripts" / "verify-change.py").is_file():
        return _print_refusal("ROOT-UNRESOLVABLE", f"verify-change.py not found under {root}")

    try:
        if args.paths or args.deleted_paths:
            flat_paths = [p for group in (args.paths or []) for p in group]
            flat_deleted = [p for group in (args.deleted_paths or []) for p in group]
            changes = explicit_changes(flat_paths, flat_deleted, root)
        else:
            changes = collect_git_changes(root, args.base, include_untracked=not args.no_untracked)
    except (RuntimeError, subprocess.TimeoutExpired) as exc:
        return _print_refusal("GIT-COLLECT-FAILED", str(exc))

    if changes.is_empty():
        return _print_refusal(
            "NO-CHANGED-PATHS",
            "no changed files found (working tree clean and no --paths/--base given); "
            "refusing to run the full suite. Pass --paths or run verify-change.py directly for a full run.",
        )

    explicit = bool(args.paths or args.deleted_paths)
    if not explicit and not args.base:
        total = len(changes.existing) + len(changes.deleted)
        broad = broad_diff_reason(total, args.max_paths, args.allow_broad)
        if broad:
            return _print_refusal("BROAD-DIFF", broad)

    argv = build_verify_argv(root, changes, args.session, args.plan, args.json, args.timeout)

    if args.dry_run:
        print(json.dumps({
            "root": str(root),
            "existing": changes.existing,
            "deleted": changes.deleted,
            "argv": argv,
            "sessionFence": bool(args.session),
        }, indent=2))
        return EXIT_OK

    if not args.session:
        print("test_changed: no --session; using verify-change --allow-unscoped "
              "(recommended: pass --session for agent work inside a session fence).", file=sys.stderr)
    print(f"test_changed: {len(changes.existing)} changed, {len(changes.deleted)} deleted -> verify-change",
          file=sys.stderr)

    try:
        proc = subprocess.run(argv, cwd=root)
    except OSError as exc:
        return _print_refusal("VERIFY-LAUNCH-FAILED", str(exc))
    if proc.returncode == 0:
        return EXIT_OK
    # verify-change already prints the named refusal; preserve its code when meaningful.
    return proc.returncode if proc.returncode in (1, 2, 64) else EXIT_VERIFY_FAILED


if __name__ == "__main__":
    raise SystemExit(main())
