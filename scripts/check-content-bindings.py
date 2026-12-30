#!/usr/bin/env python3
"""AE-6.4 content-binding gate: validates data/tuning/content-binding-registry.v1.json.

Exit 0 when every required content kind declares and points at its producer -> binding record ->
actor path -> sheet surface -> runtime consumer with evidence, and the twelve absolute attributes
match canonical tuning. Exit 1 naming every unbound kind/field/vocabulary mismatch otherwise.
"""
from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from lib.content_bindings import validate  # noqa: E402

REPO = Path(__file__).resolve().parent.parent


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Validate Keepverse content-binding coverage.")
    parser.add_argument("--root", type=Path, default=REPO, help="gk-core root (default: script parent repo)")
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args(argv)
    errors = validate(args.root)
    if args.json:
        print(json.dumps({"gate": "content-bindings", "verdict": "FAIL" if errors else "OK", "errors": errors}, indent=2))
    elif errors:
        print("CONTENT-BINDING GATE FAILED", file=sys.stderr)
        for error in errors:
            print(f"  {error}", file=sys.stderr)
    else:
        print("CONTENT-BINDING GATE OK")
    return 1 if errors else 0


if __name__ == "__main__":
    raise SystemExit(main())
