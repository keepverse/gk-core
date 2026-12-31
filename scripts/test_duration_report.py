#!/usr/bin/env python3
"""Per-test duration report from a VSTest .trx file.

`dotnet test` writes a .trx (TestResults/<host>_<date>.trx) on every run with
each test's duration, but nothing in the default console output surfaces it —
so "which tests are slow" used to require hand-parsing XML. This prints the
ranked tables instead:

    python scripts/test_duration_report.py                 # newest trx under tests/
    python scripts/test_duration_report.py PATH.trx --top 40 --classes 15

Durations are wall-clock per test under whatever parallelism the run used, so
compare classes back-to-back on the same box (see test-shards.v1.json's _meta
note on readings); absolute seconds are load-sensitive, rankings are not.
"""
import argparse
import collections
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
DUR = re.compile(r"(?:(\d+):)?(\d{1,2}):(\d{2})(?:\.(\d+))?")


def duration_seconds(text):
    if not text:
        return 0.0
    m = DUR.match(text.strip())
    if not m:
        return 0.0
    return (int(m.group(1) or 0) * 3600 + int(m.group(2)) * 60
            + int(m.group(3)) + float("0." + (m.group(4) or "0")))


def newest_trx(root):
    candidates = sorted(root.glob("tests/*/TestResults/*.trx"),
                        key=lambda p: p.stat().st_mtime, reverse=True)
    if not candidates:
        raise SystemExit(f"no .trx under {root / 'tests'}/*/TestResults — run dotnet test first")
    return candidates[0]


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("trx", nargs="?", help="path to .trx (default: newest under tests/)")
    parser.add_argument("--top", type=int, default=25, help="slowest individual tests to list")
    parser.add_argument("--classes", type=int, default=15, help="slowest classes (by total) to list")
    args = parser.parse_args()

    root = Path(__file__).resolve().parent.parent
    trx = Path(args.trx) if args.trx else newest_trx(root)
    tree = ET.parse(trx)

    tests = []
    for r in tree.iter(NS + "UnitTestResult"):
        name = r.get("testName") or ""
        tests.append((name, duration_seconds(r.get("duration")), r.get("outcome")))
    if not tests:
        raise SystemExit(f"{trx}: no UnitTestResult entries")

    passed = sum(1 for _, _, o in tests if o == "Passed")
    failed = sum(1 for _, _, o in tests if o == "Failed")
    total = sum(d for _, d, _ in tests)
    print(f"{trx}")
    print(f"tests={len(tests)} passed={passed} failed={failed} "
          f"sum_durations={total:.1f}s (wall is lower: collections run in parallel)\n")

    print(f"top {args.top} slowest tests:")
    for name, sec, outcome in sorted(tests, key=lambda t: -t[1])[:args.top]:
        mark = " FAIL" if outcome == "Failed" else ""
        print(f"  {sec:8.1f}s {name}{mark}")

    by_class = collections.defaultdict(float)
    count = collections.defaultdict(int)
    for name, sec, _ in tests:
        cls = name.rsplit(".", 1)[0] if "." in name else name
        by_class[cls] += sec
        count[cls] += 1
    print(f"\ntop {args.classes} slowest classes (total, avg/test):")
    for cls, sec in sorted(by_class.items(), key=lambda kv: -kv[1])[:args.classes]:
        print(f"  {sec:8.1f}s avg={sec / count[cls]:6.1f}s n={count[cls]:3d} {cls}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
