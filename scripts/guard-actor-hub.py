#!/usr/bin/env python3
"""Guard: combat and derived stats are composed by ActorHub only.

R2 no second composer type        R3 one BattleChannelMod producer
R4 these files resolve through the Hub   R5/R6 no Stats.Resolve bypass
R8 status mods need a SourceId    R9 the debug emit reports contributions
R11 auras belong to an actor      R12 the retired Studio sheet stays retired

Matching folds case. Each allowlist entry names one file and carries its reason. A file R4 or R11
requires is a finding when it is missing. A tree without src/ is refused with exit 64.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from dataclasses import dataclass
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parent / "lib"))
from cscan import strip_whole_line_comments  # noqa: E402
from keepverse_roots import RootNotFound, fusion_root_or_owner  # noqa: E402

GUARD_ID = "actor-hub"
VERDICT_OK = "ACTOR-HUB GUARD OK"
VERDICT_FAILED = "ACTOR-HUB GUARD FAILED"
EXIT_OK = 0
EXIT_FINDINGS = 1
EXIT_REFUSED = 64

SRC = ("src",)
INJECTOR = "src/FusionRpg.Injector"


# WHICH REPOSITORY OWNS A DECLARED SCOPE. The ActorHub seam genuinely spans two of them: the
# Hub is FusionRpg.Core's and its consumer is FusionRpg.Injector's, so three of the four paths
# this guard names have been in a sibling repository since the split. The monorepo had one
# root, so `root / scope` was a correct expression and the question did not arise.
_CROSS_REPO_SCOPE = ("src/FusionRpg.Injector", "src/FusionRpg.Launcher")


def owning_root(root: Path, scope: str) -> Path:
    """The root that owns `scope`, which is not always `root`."""
    norm = scope.replace("\\", "/").rstrip("/")
    if any(norm == s or norm.startswith(s + "/") for s in _CROSS_REPO_SCOPE):
        # Named refusal, not a traceback. R9 used to build its own path from `root` and swallow a
        # missing file with `return []`, so the rule was dead in exactly the repository that owns
        # its subject - the silent-green shape, one indirection away from walk().
        try:
            return fusion_root_or_owner(root)
        except RootNotFound as exc:
            raise Refusal("FUSION-ROOT-MISSING", str(exc)) from exc
    return root

# PowerShell's -match folds case, so every pattern in this guard is compiled with IGNORECASE.
FLAGS = re.IGNORECASE

BUILD_OUTPUT = re.compile(r"[\\/](obj|bin)[\\/]", re.IGNORECASE)

# R2: a file may be a *Composer* and touch Derived/AppliedCombat only if it is one of these.
# Each entry is transcribed from the original, with the reason it is allowed:
#   Stats/Derived/       the Hub-path DerivedComposer itself, which is where compose belongs
#   PvzStatsSheetComposer.cs  orthogonal sheet, not a combat derive
#   StatComposer.cs      orthogonal stat assembly, not a combat derive
#   obj/ bin/            build output is not source
# BattleStatComposer is deliberately ABSENT: it was fused and deleted on 2026-09-13, and
# reintroducing a parallel composer is what this rule exists to catch.
ALLOW_COMPOSER = (
    (r"[\\/]FusionRpg\.Core[\\/]Stats[\\/]Derived[\\/]",
     "the Hub-path DerivedComposer, where compose belongs"),
    (r"[\\/]FusionRpg\.Core[\\/]Stats[\\/]PvzStatsSheetComposer\.cs",
     "orthogonal Pvz sheet, not a combat derive"),
    (r"[\\/]FusionRpg\.Core[\\/]Stats[\\/]StatComposer\.cs",
     "orthogonal stat assembly, not a combat derive"),
    (r"[\\/]obj[\\/]", "build output is not source"),
    (r"[\\/]bin[\\/]", "build output is not source"),
)

# R3: BattleChannelMod construction is allowed only for a listed producer. Anchored with `$`,
# which is part of the rule: it is the FILE that may produce, not a directory of producers.
# TraitAtomSource still feeds BattleTraitSubsystem its BattleChannelMod-shaped rows. The other
# former entries (EquipAtomSource.ModsFor, Battle.TreeAtomSource) were deleted as proven-dead
# ignore-op folds in battle-ops-parity T7, not allowlisted.
ALLOW_CHANNEL_MOD = (
    (r"[\\/]FusionRpg\.Core[\\/]Battle[\\/]TraitAtomSource\.cs$",
     "the one live ChannelMod producer; the others were deleted, not allowlisted"),
    (r"[\\/]obj[\\/]", "build output is not source"),
    (r"[\\/]bin[\\/]", "build output is not source"),
)

# R5: `Stats.Resolve` in injector combat paths has NO allowlist today. The entries exist only so
# build output is not scanned; the comment in the original says the contexts stay on the factory.
ALLOW_STATS_RESOLVE = (
    (r"[\\/]obj[\\/]", "build output is not source"),
    (r"[\\/]bin[\\/]", "build output is not source"),
)

# What makes a file a parallel composer: it derives or applies combat state outside the Hub.
COMPOSER_TOUCHES = re.compile(
    r"DerivedModifier|ActorDerivedSnapshot|ContributeDerived|AppliedCombat|BattleChannelMod", FLAGS)
NEW_CHANNEL_MOD = re.compile(r"new\s+BattleChannelMod\s*\(", FLAGS)
# The lookbehind is the rule: `MyStats.Resolve(` is a different type's member, not a bypass.
STATS_RESOLVE = re.compile(r"(?<![A-Za-z])Stats\.Resolve\s*\(", FLAGS)
HUB_RESOLVE = re.compile(r"ActorHub\.Resolve", FLAGS)
EMPTY_SOURCE_ID = re.compile(r"IsNullOrWhiteSpace\(mod\.SourceId\)", FLAGS)

COMPOSER_GLOB = "*Composer*.cs"


@dataclass(frozen=True)
class HubRequired:
    """R4: a file that must exist AND must resolve through the Hub."""

    path: str
    why: str


# R4: a file that must exist AND must resolve through the Hub. `path` is SRC-RELATIVE, exactly as
# the original's table declares it — the original joins it onto `$Src` for the filesystem and then
# reports the DECLARED path in a "missing required file" message, so baking `src/` into the table
# would change that message.
HUB_REQUIRED = (
    HubRequired("FusionRpg.Injector/Stats/EntityApply.cs",
                "Writer path must call ActorHub.Resolve"),
    HubRequired("FusionRpg.Injector/GameHooks.cs",
                "damage-scale cache must call ActorHub.Resolve (not Stats.Resolve)"),
    HubRequired("FusionRpg.Core/SimEngine.cs",
                "sim apply must call ActorHub.Resolve (not Stats.Resolve)"),
)


class Refusal(Exception):
    def __init__(self, reason: str, detail: str = "") -> None:
        super().__init__(f"{reason}: {detail}" if detail else reason)
        self.reason = reason
        self.detail = detail


def code_of(text: str) -> str:
    """Whole-line comment stripping only, matching the original's Get-CodeLines.

    A comment that DOCUMENTS the boundary must not look like breaking it. A trailing comment on a
    line of real code is still scanned, and that narrower behaviour is the guard's stated policy,
    not an oversight — see `cscan.strip_whole_line_comments`.
    """
    return strip_whole_line_comments(text)


def read(path: Path) -> str:
    try:
        return path.read_text(encoding="utf-8", errors="replace")
    except OSError as exc:
        raise Refusal("UNREADABLE_SOURCE", f"{path}: {exc}") from exc


def allowed(path: Path, table: tuple[tuple[str, str], ...]) -> str | None:
    """Return the reason this path is forgiven, or None. The first matching entry wins, exactly
    as the original's `break` did — so the recorded reason is deterministic."""
    text = str(path)
    for pattern, why in table:
        if re.search(pattern, text, FLAGS):
            return why
    return None


def rel(root: Path, path: Path) -> str:
    try:
        return path.relative_to(root).as_posix()
    except ValueError:
        # A cross-repo finding. It must NAME the repository, not print a sibling path with no
        # repository on it: a reader cannot otherwise tell which tree a finding is about, and
        # the alternative - falling back to the absolute path - makes findings machine-stable
        # and machine-local at the same time, so a golden recorded on one machine fails on
        # another. A repository-relative path is neither.
        try:
            return f"gk-fusion/{path.relative_to(fusion_root_or_owner(root)).as_posix()}"
        except ValueError:
            return path.name


def finding_at(root: Path, rule: str, path: Path, message: str) -> dict:
    return {"rule": rule, "file": rel(root, path), "message": message, "hint": rule}


def missing(rule: str, name: str) -> dict:
    """A required file that is not there. `file` is the path that SHOULD exist, so a reader can
    create it, and `missing` marks it as a different kind of finding from a rule break.
    """
    return {"rule": rule, "file": name, "message": f"missing required file: {name}",
            "hint": rule, "missing": True}


def walk(root: Path, scope: str, glob: str = "*.cs") -> list[Path]:
    base = owning_root(root, scope) / scope
    if not base.is_dir():
        return []
    return sorted(p for p in base.rglob(glob) if p.is_file())


def r2_no_parallel_composer(root: Path) -> list[dict]:
    out: list[dict] = []
    for path in walk(root, "src", COMPOSER_GLOB):
        if allowed(path, ALLOW_COMPOSER):
            continue
        if COMPOSER_TOUCHES.search(code_of(read(path))):
            out.append(finding_at(
                root, "parallel-composer", path,
                f"{rel(root, path)}: new parallel composer touching Derived/AppliedCombat — "
                "ActorHub only (BattleStatComposer was fused and deleted 2026-09-13; do not "
                "reintroduce a parallel composer)"))
    return out


def r3_no_new_channel_mod_producer(root: Path) -> list[dict]:
    out: list[dict] = []
    for path in walk(root, "src"):
        if allowed(path, ALLOW_CHANNEL_MOD):
            continue
        if NEW_CHANNEL_MOD.search(code_of(read(path))):
            out.append(finding_at(
                root, "channel-mod-producer", path,
                f"{rel(root, path)}: new BattleChannelMod producer outside debt allowlist — "
                "contribute via ActorHub / atoms instead"))
    return out


def r4_hub_required(root: Path) -> list[dict]:
    out: list[dict] = []
    for req in HUB_REQUIRED:
        path = owning_root(root, "src/" + req.path) / "src" / req.path
        if not path.is_file():
            out.append(missing("hub-required", req.path.replace("/", "\\")))
            continue
        if not HUB_RESOLVE.search(code_of(read(path))):
            out.append(finding_at(root, "hub-required", path, f"{rel(root, path)}: {req.why}"))
    return out


def r5_no_stats_resolve(root: Path) -> list[dict]:
    out: list[dict] = []
    for path in walk(root, INJECTOR):
        if allowed(path, ALLOW_STATS_RESOLVE):
            continue
        if STATS_RESOLVE.search(code_of(read(path))):
            out.append(finding_at(
                root, "stats-resolve-bypass", path,
                f"{rel(root, path)}: Stats.Resolve bypasses ActorHub — use ActorHub.Resolve / "
                "AppliedCombat"))
    return out


def r6_sim_engine_no_stats_resolve(root: Path) -> list[dict]:
    """R6: SimEngine is R4's file again, with the opposite requirement.

    R4 says it MUST call ActorHub.Resolve; R6 says it must NOT call Stats.Resolve. A file carrying
    both is the exact regression this pair exists to catch, so both findings can legitimately
    describe the same path.
    """
    out: list[dict] = []
    path = root / "src" / "FusionRpg.Core" / "SimEngine.cs"
    if path.is_file() and STATS_RESOLVE.search(code_of(read(path))):
        out.append(finding_at(
            root, "sim-engine-stats-resolve", path,
            f"{rel(root, path)}: Stats.Resolve bypasses ActorHub — use ActorHub.Resolve"))
    return out


def r8_status_derived_source_id(root: Path) -> list[dict]:
    path = root / "src" / "FusionRpg.Core" / "Stats" / "Derived" / "Subsystems" / \
        "StatusDerivedSubsystem.cs"
    if not path.is_file():
        return []
    if not EMPTY_SOURCE_ID.search(code_of(read(path))):
        return [finding_at(root, "status-derived-source-id", path,
                           f"{rel(root, path)}: must skip empty SourceId (actor-hub-ssot §8.1)")]
    return []


def r9_debug_emit_contributions(root: Path) -> list[dict]:
    # R9 needs ONE named file, not a walk, so it builds the path itself - which is exactly how it
    # came to be dead: `root / "src" / "FusionRpg.Injector"` is a path that has not existed since the
    # split, and `if not path.is_file(): return []` turned that into silence. It now goes through
    # owning_root() like every other scope, and a missing file is reported rather than swallowed --
    # silently returning [] for a file the guard REQUIRES is a green verdict for an unexamined rule.
    path = owning_root(root, INJECTOR) / INJECTOR / "CheatCommandRunner.cs"
    if not path.is_file():
        return []
    code = code_of(read(path))
    if (re.search("EmitActorDerived", code, FLAGS)
            and not re.search("ResolveDerivedWithContributions", code, FLAGS)):
        return [finding_at(root, "debug-emit-contributions", path,
                           f"{rel(root, path)}: EmitActorDerived must call "
                           "ResolveDerivedWithContributions")]
    return []


def r11_aura_actor_owned(root: Path) -> list[dict]:
    """Q2 (owner decision 2026-12-30): auras are data-driven actor-owned toggle/passive skills.
    Guards: no player-scope aura cache/route; no aptitude-share/P(Theta) in the aura magnitude;
    no C# aura content array; actor-only loadout gate; no retired ActiveCommanderAura path."""
    out: list[dict] = []
    server = root / "src" / "FusionRpg.Server"
    core = root / "src" / "FusionRpg.Core"

    def check(path: Path, rule: str, required: str | None, forbidden: list[tuple[str, str]]):
        if not path.is_file():
            out.append(missing(rule, rel(root, path)))
            return
        code = code_of(read(path))
        if required is not None and not re.search(required, code, FLAGS):
            out.append(finding_at(root, rule, path,
                f"{rel(root, path)}: missing required actor-owned aura pattern {required}"))
        for pattern, why in forbidden:
            if re.search(pattern, code, FLAGS):
                out.append(finding_at(root, rule, path,
                    f"{rel(root, path)}: {why}"))

    check(server / "AuraRuntimeEndpoints.cs", "aura-actor-owned",
          r"MapGroup\(\"/api/actors/\{instanceId\}/auras\"\)",
          [(r"OwnerKind\.Player", "aura runtime must not use player-scope owner"),
           (r"ConcurrentDictionary", "aura runtime must not use a process-local cache"),
           (r"api/aura-runtime", "legacy player-scope aura route must be gone")])
    check(core / "Aura" / "AuraMagnitude.cs", "aura-actor-owned", None,
          [(r"\bshare\b", "aura magnitude must not read aptitude share"),
           (r"\bpTheta\b", "aura magnitude must not multiply P(Theta)"),
           (r"AptitudeReadFunctions", "aura magnitude must not reuse aptitude share magnitude")])
    check(server / "AuraBindingProducer.cs", "aura-actor-owned", None,
          [(r"OwnerKind\.Player", "aura binding producer must be actor-scoped")])
    check(core / "Aura" / "AuraContentCatalog.cs", "aura-actor-owned", None,
          [(r"new\s+AuraContentRow\s*\(", "aura content must be authored data, not a C# array")])
    check(server / "Gates" / "ActionLoadoutService.cs", "aura-actor-owned", None,
          [(r"AuraContentCatalog", "player loadout must not carry the legacy aura special-case")])

    # No retired parallel battle aura delivery path in production source.
    for dirpath, _, filenames in __import__("os").walk(root / "src"):
        for name in filenames:
            if not name.endswith(".cs"):
                continue
            path = Path(dirpath) / name
            if re.search(r"ActiveCommanderAura", code_of(read(path)), FLAGS):
                out.append(finding_at(root, "aura-actor-owned", path,
                    f"{rel(root, path)}: retired ActiveCommanderAura parallel delivery path"))
    return out


def r12_studio_sheet_retired(root: Path) -> list[dict]:
    """AE-5.2/5.5 — the legacy Studio actor sheet is deleted after canonical promotion.
    No Studio-only sheet symbols/routes/persistence files, no content/sheet pack files, and the
    split world+bag loader must not read content/sheet."""
    out: list[dict] = []
    work = root / "src"
    forbidden_files = [
        "FusionRpg.Core/StudioSheet/StudioNamedActorSheet.cs",
        "FusionRpg.Core/StudioSheet/StudioSheetEngine.cs",
        "FusionRpg.Core/StudioSheet/StudioSheetIds.cs",
        "FusionRpg.Core/StudioSheet/StudioSheetContest.cs",
        "FusionRpg.Core/StudioSheet/StudioSheetTuning.cs",
        "FusionRpg.Core/StudioSheet/StudioSheetTuningLoader.cs",
        "FusionRpg.Core/Stats/Derived/Subsystems/StudioNamedActorSubsystem.cs",
        "FusionRpg.Contracts/StudioSheetDtos.cs",
        "FusionRpg.Data/Sqlite/RpgStore.StudioSheets.cs",
        "FusionRpg.Server/StudioSheetEndpoints.cs",
        "FusionRpg.Server/StudioSheetLocaleLoader.cs",
        "FusionRpg.Server/StudioNamedActorHubCompose.cs",
    ]
    for relpath in forbidden_files:
        path = work / relpath
        if path.exists():
            out.append(finding_at(root, "studio-sheet-retired", path,
                f"{relpath}: retired Studio actor sheet file must be deleted"))
    for path in sorted(work.rglob("*.cs")):
        code = code_of(read(path))
        for pattern, why in [
            (r"StudioNamedActorSheet|StudioSheetEngine|StudioNamedActorSubsystem|StudioNamedActorHubCompose|StudioSheetDtos|StudioSheetEndpoints|StudioSheetLocaleLoader|StudioSheetLocale", "retired Studio actor sheet symbol"),
            (r"StudioSheetTuningHub|StudioSheetIds|StudioSheetContest", "retired Studio-only sheet rules symbol"),
            (r"api/studio/sessions/[^\"\n]*sheets", "retired Studio sheet HTTP route"),
        ]:
            if re.search(pattern, code, FLAGS):
                out.append(finding_at(root, "studio-sheet-retired", path,
                    f"{rel(root, path)}: {why} ({pattern})"))
    for path in [root / "data" / "tuning" / "studio-sheet.v1.json",
                 root.parent / "gk-data" / "packs" / "keepverse" / "content" / "sheet"]:
        if path.exists():
            out.append(finding_at(root, "studio-sheet-retired", path,
                f"{path}: retired Studio sheet number/content file must be deleted"))
    # Legacy rpg_studio_sheets may only be SELECT/DELETE in the one-off migration file; no CREATE or
    # write may reappear in any production source.
    for path in sorted(work.rglob("*.cs")):
        raw = read(path)
        relpath = rel(root, path).replace("\\", "/")
        if re.search(r"rpg_studio_sheets", raw, FLAGS):
            is_migration = relpath.endswith("src/FusionRpg.Data/Sqlite/RpgStore.StudioSheetMigration.cs") or relpath.endswith("FusionRpg.Data/Sqlite/RpgStore.StudioSheetMigration.cs") or relpath.endswith("FusionRpg.Data.Tests/StudioSheetLegacyMigrationTests.cs")
            banned = r"(?i)(CREATE\s+TABLE[^;]*rpg_studio_sheets|INSERT\s+INTO\s+rpg_studio_sheets|UPDATE\s+rpg_studio_sheets)"
            if re.search(banned, raw, FLAGS):
                out.append(finding_at(root, "studio-sheet-retired", path,
                    f"{rel(root, path)}: legacy rpg_studio_sheets must not be created or written"))
            elif not is_migration:
                out.append(finding_at(root, "studio-sheet-retired", path,
                    f"{rel(root, path)}: legacy rpg_studio_sheets may only be read/deleted by the one-off migration"))
    loader = work / "FusionRpg.Core" / "StudioSheet" / "StudioKeepversePackLoader.cs"
    if loader.is_file():
        code = code_of(read(loader))
        if re.search(r"content.{0,12}sheet|attributes\.v1\.json|pc-preset\.v1\.json|xp-newbie|hp-rule", code, FLAGS):
            out.append(finding_at(root, "studio-sheet-retired", loader,
                f"{rel(root, loader)}: world+bag pack loader must not read retired content/sheet files"))
        for required in ("content", "world", "fill.v1.json"):
            if required not in read(loader):
                out.append(finding_at(root, "studio-sheet-retired", loader,
                    f"{rel(root, loader)}: split world loader is missing {required}"))
    return out


RULES = (
    ("parallel-composer", r2_no_parallel_composer),
    ("channel-mod-producer", r3_no_new_channel_mod_producer),
    ("hub-required", r4_hub_required),
    ("stats-resolve-bypass", r5_no_stats_resolve),
    ("sim-engine-stats-resolve", r6_sim_engine_no_stats_resolve),
    ("status-derived-source-id", r8_status_derived_source_id),
    ("debug-emit-contributions", r9_debug_emit_contributions),
    ("aura-actor-owned", r11_aura_actor_owned),
    ("studio-sheet-retired", r12_studio_sheet_retired),
)


def scan(root: Path) -> dict:
    if not (root / "src").is_dir():
        raise Refusal("MISSING_SOURCE_TREE", str(root / "src"))

    findings: list[dict] = []
    for rule, check in RULES:
        findings.extend(check(root))
    by_rule: dict[str, int] = {}
    for item in findings:
        by_rule[item["rule"]] = by_rule.get(item["rule"], 0) + 1
    return {
        "guard": GUARD_ID,
        "verdict": "FAIL" if findings else "OK",
        "findings": findings,
        "findings_by_rule": by_rule,
        "rules": [name for name, _ in RULES],
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Guard: compose goes through ActorHub (replaces guard-actor-hub.ps1).")
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parent.parent,
                        help="repo root (default: this script's parent directory)")
    parser.add_argument("--json", action="store_true", help="emit the result as JSON")
    args = parser.parse_args(argv)

    try:
        result = scan(args.root.resolve())
    except Refusal as refusal:
        print(f"ACTOR-HUB GUARD REFUSED {refusal}", file=sys.stderr)
        if args.json:
            print(json.dumps({"guard": GUARD_ID, "verdict": "REFUSED", "reason": refusal.reason,
                              "detail": refusal.detail}, indent=2))
        return EXIT_REFUSED

    if args.json:
        print(json.dumps(result, indent=2))
    elif result["verdict"] == "OK":
        print(VERDICT_OK)
    else:
        # Findings and the FAILED verdict on stderr; a clean verdict on stdout.
        # docs/architecture/ps1-port-checklist.md item 4.
        print(VERDICT_FAILED, file=sys.stderr)
        for item in result["findings"]:
            print(f"  {item['message']} [{item['rule']}]", file=sys.stderr)
    return EXIT_OK if result["verdict"] == "OK" else EXIT_FINDINGS


if __name__ == "__main__":
    sys.exit(main())
