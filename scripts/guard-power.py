#!/usr/bin/env python3
"""Guard: one power ladder.

G1 no literal curve field in Core/Power outside the loader.
G2 no private f(level) outside Core/Power. It over-matches; the allowlist names the cost ladders.
G4 every power-scale.v*.json reproduces its own pin.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from cscan import strip_whole_line_comments  # noqa: E402

GUARD_ID = "power"
VERDICT_OK = "POWER GUARD OK — one ladder, pin holds, no private f(level)"
VERDICT_FAILED = "POWER GUARD FAILED:"
EXIT_OK = 0
EXIT_FAILED = 1
# The guard could not run. Not the same as a finding.
EXIT_REFUSED = 64

POWER_DIR = ("src", "FusionRpg.Core", "Power")
TUNING_DIR = ("data", "tuning")
TUNING_GLOB = "power-scale.v*.json"
BUILD_OUTPUT = ("obj", "bin")

# G1: a literal curve field in Core/Power outside the loader. PowerTuningLoader.cs reads the tuning
# files, and PowerTuning.cs is exempt too: the three FixedC/PinIndex/PinValue anchor consts
# legitimately live there BY DESIGN (an ask-first ADR, not a tuning edit - its own doc comment), and
# Build()'s belt-and-braces re-derivation is structural verification math, not a second curve.
G1_EXEMPT = ("PowerTuningLoader.cs", "PowerTuning.cs")
# FOLDS CASE, because the original used `-match`.
G1_PATTERN = re.compile(r"\b(CMilli|AMilli|BMilli|PinIndex|PinValue)\s*[:=]\s*-?\d", re.IGNORECASE)

# G2: a method taking a level/lvl/index parameter, doing arithmetic on it, and returning a
# numeric type, outside Core/Power. The heuristic over-matches BY DESIGN (spec-power-guard.md §2.2);
# the allowlists are the safety valve, and every entry in the default is reasoned in the original's
# own param block. The inline (?i) makes this case-insensitive, as the original's was.
G2_PATTERN = re.compile(
    r"^[ \t]*(public|internal|private|protected|static)[^(=;]*\b(int|long|double|float)\s+\w+\s*"
    r"\([^)]*\b(level|lvl|index)\b[^)]*\)",
    re.IGNORECASE | re.MULTILINE)
PARAM_PATTERN = re.compile(r"\b(level|lvl|index)\b", re.IGNORECASE)
# The body window: the parameter name combined with +, - or * in either order. FOLDS CASE, because the
# original used `-notmatch`.
BODY_ARITHMETIC = 600
BODY_AFTER = re.compile(r"([A-Za-z0-9_]+)\s*[*+\-]|[*+\-]\s*([A-Za-z0-9_]+)")

# Cost ladders and self-level terms, not a second power curve.
G2_ALLOWLIST = ("PatronPolicy.cs", "RpgProgression.cs", "EnhancePolicy.cs",
                "SpeciesProgression.cs", "MasteryIndex.cs")


class Refusal(Exception):
    """A named precondition failure. Nothing is reported as clean when this is raised."""

    def __init__(self, reason: str, detail: str = "") -> None:
        super().__init__(f"{reason}: {detail}" if detail else reason)
        self.reason = reason
        self.detail = detail


def code_lines(text: str) -> list[str]:
    """Lines with comment-only lines BLANKED, not removed.

    Blanking rather than dropping is what keeps each entry's index equal to its real 1-based line
    number, which is what lets G1 report `file:line` rather than a position in a stripped blob. The
    original did this inline; `cscan.strip_whole_line_comments` is the same policy under a name, and
    it is deliberately WEAKER than full comment awareness — a trailing comment on a line of real code
    is still scanned, because a comment documenting the boundary must never look like breaking it.
    """
    return strip_whole_line_comments(text).split("\n")


def _rel(root: Path, path: Path) -> str:
    """Repository-relative path, forward-slashed, as the registry and the specs are written in."""
    try:
        return path.relative_to(root).as_posix()
    except ValueError:
        return path.as_posix()


def check_g1(root: Path, g1_allowlist: list[str]) -> list[str]:
    power_dir = root.joinpath(*POWER_DIR)
    exempt = set(G1_EXEMPT) | set(g1_allowlist)
    findings: list[str] = []
    for path in sorted(power_dir.glob("*.cs")):
        if path.name in exempt:
            continue
        rel = _rel(root, path)
        for index, line in enumerate(code_lines(path.read_text(encoding="utf-8", errors="replace"))):
            if G1_PATTERN.search(line):
                findings.append(
                    f"G1 {rel}:{index + 1}: literal curve field outside PowerTuningLoader "
                    f"— {line.strip()}")
    return findings


def check_g2(root: Path, g2_allowlist: list[str]) -> list[str]:
    src = root / "src"
    power_dir = root.joinpath(*POWER_DIR)
    findings: list[str] = []
    allow = set(g2_allowlist)
    for path in sorted(src.rglob("*.cs")):
        # Core/Power is the older engine's scale. Keepverse.* reads its own from tuning.json.
        if path.relative_to(src).parts[0].startswith("Keepverse."):
            continue
        parts = set(path.parts)
        if parts & set(BUILD_OUTPUT):
            continue
        if power_dir in path.parents:
            continue
        rel = _rel(root, path)
        text = "\n".join(code_lines(path.read_text(encoding="utf-8", errors="replace")))
        for match in G2_PATTERN.finditer(text):
            param = PARAM_PATTERN.search(match.group(0))
            if not param:
                continue
            name = param.group(0)
            window = text[match.start():match.start() + BODY_ARITHMETIC]
            if not _does_arithmetic(window, name):
                continue
            line_no = text.count("\n", 0, match.start()) + 1
            if path.name not in allow:
                findings.append(
                    f"G2 {rel}:{line_no}: private f({name})-shaped method outside Core/Power")
    return findings


def _does_arithmetic(window: str, name: str) -> bool:
    """Is `name` combined with +, - or * in the window, in either order?

    The original built the pattern as `[regex]::Escape($paramName) + '\\s*[*+\\-]'` OR
    `'[*+\\-]\\s*' + [regex]::Escape($paramName)`, and skipped the match when neither held. A window
    is only 600 characters, so this is a cheap scan of a bounded string rather than a second regex
    over the file.
    """
    escaped = re.escape(name)
    after = re.compile(escaped + r"\s*[*+\-]", re.IGNORECASE)
    before = re.compile(r"[*+\-]\s*" + escaped, re.IGNORECASE)
    return bool(after.search(window) or before.search(window))


def _curve_int(curve: dict, key: str, rel: str) -> tuple[int | None, list[str]]:
    """Read one curve field as an exact integer, or explain why it is not one.

    Fail CLOSED: the original's `[long]$curve.missing` was 0, and a file whose `bMilli` is absent can
    still divide its pin exactly and pass G4. A tuning file that does not state its own curve is a
    finding, because G4 exists to re-derive the pin rather than trust what the file claims.
    """
    if key not in curve:
        return None, [f"G4 {rel}: curve.{key} is absent, so the pin cannot be re-derived"]
    value = curve[key]
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return None, [f"G4 {rel}: curve.{key} is not a number ({value!r})"]
    if isinstance(value, float) and not value.is_integer():
        return None, [f"G4 {rel}: curve.{key} is not a whole number ({value!r})"]
    return int(value), []


def check_g4(root: Path) -> list[str]:
    """Every power-scale.v*.json must reproduce its own pinValue, re-derived here rather than trusted
    from the C# loader. This guard runs standalone, pre-build, which is the point: it mirrors
    `PowerTuning.Build`'s own belt-and-braces check without needing the build.

    A repository with no `gk-core/data/tuning` at all has nothing for G4 to check, which is distinct from
    having the directory and no matching file - also legal, and also checks nothing.
    """
    tuning_dir = root.joinpath(*TUNING_DIR)
    if not tuning_dir.is_dir():
        return []
    findings: list[str] = []
    for path in sorted(tuning_dir.glob(TUNING_GLOB)):
        rel = _rel(root, path)
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError) as exc:
            findings.append(f"G4 {rel}: not readable JSON, so the pin cannot be re-derived: {exc}")
            continue
        curve = data.get("curve") if isinstance(data, dict) else None
        if not isinstance(curve, dict):
            findings.append(f"G4 {rel}: no 'curve' object, so the pin cannot be re-derived")
            continue

        values: dict[str, int] = {}
        broke = False
        for key in ("cMilli", "bMilli", "pinIndex", "pinValue"):
            value, problems = _curve_int(curve, key, rel)
            findings += problems
            if value is None:
                broke = True
                continue
            values[key] = value
        if broke:
            continue

        pin_index = values["pinIndex"]
        if pin_index <= 0:
            findings.append(f"G4 {rel}: pinIndex must be positive, got {pin_index}")
            continue

        # Halve before multiplying, the same shape as PowerLadder.TriangularMilli: it avoids forming
        # the un-halved product, which is the exact overflow PowerLadder.cs's own comment documents
        # finding. Python integers do not overflow, so this is belt-and-braces rather than a
        # necessity - kept because the shape is the documented one and the comment explains why.
        if pin_index % 2 == 0:
            half, other = pin_index // 2, pin_index - 1
        else:
            half, other = (pin_index - 1) // 2, pin_index
        triangular = values["bMilli"] * half * other

        numerator = values["pinValue"] * 1000 - values["cMilli"] - triangular
        if numerator % pin_index != 0:
            findings.append(
                f"G4 {rel}: bMilli={values['bMilli']} does not divide the pin exactly at "
                f"pinIndex={pin_index}")
            continue
        a_milli = numerator // pin_index
        pin_check = values["cMilli"] + a_milli * pin_index + triangular
        if pin_check != values["pinValue"] * 1000:
            findings.append(
                f"G4 {rel}: pin broken — P({pin_index})*1000 = {pin_check}, "
                f"expected {values['pinValue'] * 1000}")
    return findings


def check(root: Path, *, g1_allowlist: list[str] | None = None,
          g2_allowlist: list[str] | None = None) -> dict:
    power_dir = root.joinpath(*POWER_DIR)
    if not power_dir.is_dir():
        raise Refusal("CORE-POWER-MISSING", str(power_dir))
    findings = check_g1(root, g1_allowlist or [])
    # `None` means "not supplied", which is DIFFERENT from "supplied empty". The first version passed an
    # empty list from main() and tested `is not None`, so the five reasoned allowlist entries were
    # silently dropped and the guard reported six false positives on the real tree - the allowlists
    # are the safety valve, and losing them turns a working guard into a red one. The default is now
    # reached only when the flag is genuinely absent.
    findings += check_g2(root, g2_allowlist if g2_allowlist is not None else list(G2_ALLOWLIST))
    findings += check_g4(root)

    by_check: dict[str, int] = {}
    for item in findings:
        key = item.split(" ", 1)[0]
        by_check[key] = by_check.get(key, 0) + 1
    return {
        "guard": GUARD_ID,
        "verdict": "FAIL" if findings else "OK",
        "findings": findings,
        "findings_by_check": by_check,
    }


def _split_list(values: list[str] | None) -> list[str]:
    """Accept `--g2-allowlist-file a.cs`, repeated, and/or comma-separated in one value.

    The original took `[string[]]$G2AllowlistFiles` and the C# suite drove it through `-File` mode as
    a plain string (`-G2AllowlistFiles Sneaky.cs`), because `-File` passes arguments as strings rather
    than re-parsing PowerShell syntax. Supporting both shapes keeps every existing caller working
    without anyone having to learn a second convention.

    AN EXPLICIT LIST REPLACES THE DEFAULT, as it did in PowerShell, where binding a single value to a
    `[string[]]` parameter overwrites the declared default rather than adding to it. The C# suite
    cannot tell the two apart: its allowlist fixture plants exactly one file in a temp root, so
    "replaced" and "appended" both exit 0. That is a good fixture for the rule and a silent one for
    this decision, so the behaviour is stated here rather than left to be discovered.
    """
    out: list[str] = []
    for value in values or []:
        for part in value.split(","):
            part = part.strip()
            if part:
                out.append(part)
    return out


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Guard: the power ladder stays the one power ladder (replaces guard-power.ps1).")
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parent.parent,
                        help="repo root (default: this script's parent directory)")
    parser.add_argument("--g1-allowlist-file", action="append", default=None, metavar="NAME",
                        help="extra file exempt from G1 (repeatable and/or comma-separated)")
    parser.add_argument("--g2-allowlist-file", action="append", default=None, metavar="NAME",
                        help="extra file exempt from G2 (repeatable and/or comma-separated)")
    parser.add_argument("--json", action="store_true", help="emit the result as JSON")
    args = parser.parse_args(argv)

    # An absent flag is None, not []. See the note in check(): the two are different and conflating
    # them silently disables the default allowlists.
    g1_extra = _split_list(args.g1_allowlist_file) if args.g1_allowlist_file is not None else None
    g2_list = _split_list(args.g2_allowlist_file) if args.g2_allowlist_file is not None else None
    try:
        result = check(args.root.resolve(),
                       g1_allowlist=(g1_extra or []) + (list(G1_EXEMPT) if g1_extra else []),
                       g2_allowlist=g2_list)
    except Refusal as refusal:
        print(f"{GUARD_ID} REFUSED: {refusal.reason} {refusal.detail}", file=sys.stderr)
        if args.json:
            print(json.dumps({"guard": GUARD_ID, "verdict": "REFUSED", "reason": refusal.reason,
                              "detail": refusal.detail, "findings": [],
                              "findings_by_check": {}}, indent=2))
        return EXIT_REFUSED

    if args.json:
        print(json.dumps(result, indent=2))
    elif result["verdict"] == "OK":
        print(VERDICT_OK)
    else:
        print(VERDICT_FAILED, file=sys.stderr)
        for finding in result["findings"]:
            print(f"  {finding}", file=sys.stderr)
    return EXIT_OK if result["verdict"] == "OK" else EXIT_FAILED


if __name__ == "__main__":
    sys.exit(main())
