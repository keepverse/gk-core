#!/usr/bin/env python3
"""Guard: the standalone assemblies keep their dependency graph (B1) and name no game host (B2).

B2 scans raw text and folds case, so a host namespace in a comment is a finding too.
"""

from __future__ import annotations

import argparse
import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

GUARD_ID = "repo-boundary"
VERDICT_OK = ("REPO BOUNDARY GUARD OK — the standalone assemblies keep their pinned graph, "
              "no host references")
VERDICT_FAILED = "REPO BOUNDARY GUARD FAILED:"
EXIT_OK = 0
EXIT_FAILED = 1

# B1: the pinned dependency graph, measured 2026-09-18 (spec-repo-boundary.md). A new edge is an
# architecture change, and decisions.md comes first.
ALLOWED_GRAPH: dict[str, tuple[str, ...]] = {
    # The actor platform knows no game, and both games stand on it without knowing each other.
    "Keepverse.Actor": (),
    "Keepverse.Kernel": (),
    "Keepverse.World": ("Keepverse.Kernel",),
    "Keepverse.Roster": ("Keepverse.Kernel",),
    "Keepverse.Rpg": ("Keepverse.Actor", "Keepverse.Kernel", "Keepverse.Roster", "Keepverse.World"),
    "Keepverse.Legion": ("Keepverse.Actor", "Keepverse.Kernel", "Keepverse.Rpg"),
    "Keepverse.Band": ("Keepverse.Actor", "Keepverse.Kernel", "Keepverse.Rpg"),
    "Keepverse.Server": ("Keepverse.Band", "Keepverse.Legion", "Keepverse.Rpg"),
    "FusionRpg.Contracts": (),
    "FusionRpg.Core": ("FusionRpg.Contracts", "Keepverse.Actor", "Keepverse.Kernel"),
    "FusionRpg.CheatCore": ("FusionRpg.Contracts",),
    "FusionRpg.Data": ("FusionRpg.Contracts", "FusionRpg.Core", "FusionRpg.CheatCore"),
    "FusionRpg.Server": ("FusionRpg.Contracts", "FusionRpg.Core", "FusionRpg.CheatCore",
                         "FusionRpg.Data"),
}

# B2: a host mod-loader is a host mod-loader whatever it is called.
HOST_ASSEMBLY_PATTERNS = ("UnityEngine", "Il2Cpp", "MelonLoader", "BepInEx", "HarmonyLib", "0Harmony")

SOURCE_SUFFIX = ".cs"


class Refusal(Exception):
    """A named precondition failure. Nothing is reported as clean when this is raised."""

    def __init__(self, reason: str, detail: str = "") -> None:
        super().__init__(f"{reason}: {detail}" if detail else reason)
        self.reason = reason
        self.detail = detail


def _local(tag: str) -> str:
    """The tag without its `{namespace}` prefix. See the module docstring on namespaced csproj."""
    return tag.rsplit("}", 1)[-1] if "}" in tag else tag


def _parse_csproj(path: Path) -> ET.Element:
    try:
        return ET.fromstring(path.read_text(encoding="utf-8"))
    except FileNotFoundError as exc:
        raise Refusal("CSPROJ-MISSING", str(path)) from exc
    except ET.ParseError as exc:
        # The original's `[xml]` cast threw here and took the whole run down.
        raise Refusal("CSPROJ-NOT-XML", f"{path}: {exc}") from exc
    except OSError as exc:
        raise Refusal("CSPROJ-UNREADABLE", f"{path}: {exc}") from exc


def project_references(csproj: ET.Element) -> list[str]:
    """Every `ProjectReference`'s assembly name, from the file name of its Include."""
    out: list[str] = []
    for node in csproj.iter():
        if _local(node.tag) != "ProjectReference":
            continue
        include = node.get("Include")
        if not include:
            continue
        out.append(Path(include.replace("\\", "/")).stem)
    return out


def host_reference_hits(csproj: ET.Element) -> list[str]:
    """`Reference` / `PackageReference` entries naming a host assembly. FOLDS CASE, as `-match` did."""
    hits: list[str] = []
    for node in csproj.iter():
        tag = _local(node.tag)
        if tag not in ("Reference", "PackageReference"):
            continue
        include = node.get("Include") or ""
        lowered = include.lower()
        for pattern in HOST_ASSEMBLY_PATTERNS:
            if pattern.lower() in lowered:
                hits.append(f"{tag} Include='{include}'")
                break
    return hits


def check_b1_b2(root: Path) -> list[str]:
    findings: list[str] = []
    for project, allowed in ALLOWED_GRAPH.items():
        csproj_path = root / "src" / project / f"{project}.csproj"
        if not csproj_path.is_file():
            # A finding, not a refusal: the graph is a statement about the repository, and a project
            # that has gone missing is a change to it. The original did the same and `continue`d.
            findings.append(f"B1 {project}: csproj not found at {csproj_path}")
            continue
        csproj = _parse_csproj(csproj_path)

        for actual in project_references(csproj):
            if actual not in allowed:
                findings.append(
                    f"B1 {project}: references '{actual}', which is not in its allowed graph "
                    f"({', '.join(allowed)}) -- a new dependency edge is an architecture change, "
                    "decisions.md first")

        for hit in host_reference_hits(csproj):
            findings.append(
                f"B2 {project}: {hit} -- host assemblies must never be referenced by a "
                "standalone-game project")

        src_dir = root / "src" / project
        if not src_dir.is_dir():
            continue
        for path in sorted(src_dir.rglob(f"*{SOURCE_SUFFIX}")):
            try:
                text = path.read_text(encoding="utf-8", errors="replace")
            except OSError as exc:
                findings.append(f"B2 {path.as_posix()}: unreadable source file: {exc}")
                continue
            lowered = text.lower()
            for pattern in HOST_ASSEMBLY_PATTERNS:
                # RAW TEXT, no comment stripping - see the module docstring. A `using UnityEngine;`
                # in a comment is flagged, and that is the intended over-match.
                if f"using {pattern.lower()}" in lowered.replace("\t", " ").replace("\n", " ") \
                        or _using_regex(pattern).search(text):
                    findings.append(
                        f"B2 {path.relative_to(root).as_posix()}: 'using {pattern}' -- a "
                        "standalone-game .cs file must never reference a host namespace")
    return findings


def _using_regex(pattern: str):
    """`using\\s+<pattern>`, folded case - the original's `-match` with an escaped pattern."""
    import re
    return re.compile(r"using\s+" + re.escape(pattern), re.IGNORECASE)


def check(root: Path) -> dict:
    findings = check_b1_b2(root)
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


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Guard: the standalone-first assembly boundary.")
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parent.parent,
                        help="repo root (default: this script's parent directory)")
    parser.add_argument("--json", action="store_true", help="emit the result as JSON")
    args = parser.parse_args(argv)

    try:
        result = check(args.root.resolve())
    except Refusal as refusal:
        print(f"{VERDICT_FAILED} {refusal.reason} {refusal.detail}", file=sys.stderr)
        if args.json:
            print(json.dumps({"guard": GUARD_ID, "verdict": "FAILED", "reason": refusal.reason,
                              "detail": refusal.detail, "findings": [],
                              "findings_by_check": {}}, indent=2))
        return EXIT_FAILED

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
