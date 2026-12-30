"""Shared validator for the AE-6.1/6.4 Keepverse content-binding registry.

Every content kind must declare producer -> binding record -> actor path -> sheet surface -> runtime
consumer with evidence tests and concrete source paths. The gate fails on:
- a missing registry or missing/duplicated required kind;
- any kind missing a required contract field (an unbound kind);
- a kind source/evidence path that does not exist;
- an absolute-attribute vocabulary that differs from canonical
  `gk-core/data/tuning/character-attributes.v1.json` (one vocabulary, ordered 12 ids/posture/labelKey).
`content_completeness` remains a missing-field metric only; this gate checks binding coverage.
"""
from __future__ import annotations

import json
from pathlib import Path
from typing import Any

REQUIRED_KINDS = (
    "species", "trait", "element", "item", "action", "aura",
    "passive", "effect-status", "preset", "absolute-attribute",
)
REQUIRED_FIELDS = ("producer", "bindingRecord", "actorPath", "sheetSurface", "runtimeConsumer")


def resolve_workspace(core_root: Path) -> Path:
    core_root = core_root.resolve()
    return core_root.parent if core_root.name == "gk-core" else core_root


def _load_json(path: Path, errors: list[str]) -> Any | None:
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        errors.append(f"missing file {path}")
    except json.JSONDecodeError as exc:
        errors.append(f"{path}: invalid JSON ({exc})")
    return None


def validate(core_root: Path) -> list[str]:
    core_root = core_root.resolve()
    workspace = resolve_workspace(core_root)
    registry_path = core_root / "data" / "tuning" / "content-binding-registry.v1.json"
    canonical_path = core_root / "data" / "tuning" / "character-attributes.v1.json"
    errors: list[str] = []
    if not registry_path.is_file():
        return [f"content-binding registry missing: {registry_path}"]
    registry = _load_json(registry_path, errors)
    canonical = _load_json(canonical_path, errors)
    if not isinstance(registry, dict):
        return errors or ["content-binding registry must be a JSON object"]
    if not isinstance(canonical, dict):
        return errors

    if registry.get("profileId") != "keepverse":
        errors.append("content-binding registry profileId must be keepverse")
    kinds = registry.get("kinds")
    if not isinstance(kinds, list) or not kinds:
        return errors + ["content-binding registry must list kinds"]

    by_kind: dict[str, dict] = {}
    for index, row in enumerate(kinds):
        if not isinstance(row, dict):
            errors.append(f"kinds[{index}] must be an object")
            continue
        kind = row.get("kind")
        if not isinstance(kind, str) or not kind.strip():
            errors.append(f"kinds[{index}] missing kind")
            continue
        if kind in by_kind:
            errors.append(f"duplicate content-binding kind '{kind}'")
            continue
        by_kind[kind] = row
        for field in REQUIRED_FIELDS:
            value = row.get(field)
            if not isinstance(value, str) or not value.strip():
                errors.append(f"unbound content kind '{kind}': missing {field}")
        evidence = row.get("evidenceTests")
        if not isinstance(evidence, list) or not evidence or not all(isinstance(e, str) and e.strip() for e in evidence):
            errors.append(f"unbound content kind '{kind}': missing evidenceTests")
        else:
            for relpath in evidence:
                if not (workspace / relpath).is_file():
                    errors.append(f"content kind '{kind}' evidence missing: {relpath}")
        paths = row.get("paths")
        if not isinstance(paths, list) or not paths or not all(isinstance(p, str) and p.strip() for p in paths):
            errors.append(f"unbound content kind '{kind}': missing source paths")
        else:
            for relpath in paths:
                if not (workspace / relpath).exists():
                    errors.append(f"content kind '{kind}' source path missing: {relpath}")

    for required in REQUIRED_KINDS:
        if required not in by_kind:
            errors.append(f"content-binding registry missing required kind '{required}'")

    attrs = canonical.get("attributes")
    if not isinstance(attrs, list) or len(attrs) != 12:
        errors.append("canonical character-attributes.v1.json must define twelve attributes")
    else:
        canonical_rows = [
            {"id": a.get("id"), "posture": a.get("posture"), "labelKey": a.get("labelKey")}
            for a in attrs if isinstance(a, dict)
        ]
        if len(canonical_rows) != 12 or len({r["id"] for r in canonical_rows}) != 12:
            errors.append("canonical attribute vocabulary must contain twelve unique ids")
        declared = registry.get("absoluteAttributes")
        if declared != canonical_rows:
            errors.append("absolute-attribute vocabulary differs from canonical character-attributes.v1.json (one vocabulary required)")

    retired_sheet = workspace / "gk-data" / "packs" / "keepverse" / "content" / "sheet"
    if retired_sheet.exists():
        errors.append("retired pack content/sheet attribute vocabulary must not exist")
    data_root = workspace / "gk-data"
    if data_root.exists():
        for path in data_root.rglob("attributes.v1.json"):
            rel = path.relative_to(workspace).as_posix()
            if "keepverse" in rel:
                errors.append(f"duplicate retired Keepverse attribute vocabulary: {rel}")
    return errors
