#!/usr/bin/env python3
"""Unit tests for scripts/test_changed.py (the agent-facing changed-path wrapper).

Runnable directly:  python scripts/test_changed_wrapper.py
Also pytest-collectable (test_ prefix).
"""
from __future__ import annotations

import importlib.util
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

MODULE_PATH = Path(__file__).with_name("test_changed.py")
# Unique loader name: pytest also collects test_changed.py as "test_changed"; do not clobber it.
_LOAD_NAME = "_test_changed_wrapper_impl"
spec = importlib.util.spec_from_file_location(_LOAD_NAME, MODULE_PATH)
assert spec and spec.loader
tc = importlib.util.module_from_spec(spec)
sys.modules[_LOAD_NAME] = tc  # dataclasses resolves cls.__module__ via sys.modules
spec.loader.exec_module(tc)


class NameStatusParsingTests(unittest.TestCase):
    def test_modified_added_and_deleted(self) -> None:
        lines = [
            "M\tsrc/Foo.cs",
            "A\tsrc/Bar.cs",
            "D\tsrc/Old.cs",
            "??\tignored-here",  # porcelain name-status never emits ??, parser ignores unknown shape safely
        ]
        existing, deleted = tc.parse_name_status(lines)
        self.assertIn("src/Foo.cs", existing)
        self.assertIn("src/Bar.cs", existing)
        self.assertIn("src/Old.cs", deleted)

    def test_rename_splits_old_deleted_and_new_existing(self) -> None:
        lines = ["R100\tsrc/OldName.cs\tsrc/NewName.cs"]
        existing, deleted = tc.parse_name_status(lines)
        self.assertEqual(existing, ["src/NewName.cs"])
        self.assertEqual(deleted, ["src/OldName.cs"])

    def test_backslashes_normalized(self) -> None:
        existing, deleted = tc.parse_name_status(["M\tsrc\\Foo.cs", "D\tsrc\\Old.cs"])
        self.assertEqual(existing, ["src/Foo.cs"])
        self.assertEqual(deleted, ["src/Old.cs"])


class ReconcileTests(unittest.TestCase):
    def test_missing_existing_path_moves_to_deleted(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            (root / "present.cs").write_text("x", encoding="utf-8")
            changes = tc.ChangeSet(existing=["present.cs", "gone.cs"], deleted=[])
            out = tc.reconcile_existence(root, changes)
            self.assertEqual(out.existing, ["present.cs"])
            self.assertEqual(out.deleted, ["gone.cs"])

    def test_dedupe_preserves_order(self) -> None:
        self.assertEqual(tc._dedupe(["a", "b", "a", "c"]), ["a", "b", "c"])


class ArgvTests(unittest.TestCase):
    def setUp(self) -> None:
        self.root = Path("D:/repo/gk-core")
        self.changes = tc.ChangeSet(existing=["src/A.cs"], deleted=["src/D.cs"])

    def test_unscoped_when_no_session(self) -> None:
        argv = tc.build_verify_argv(self.root, self.changes, None, True, False, 123.0)
        self.assertIn("--allow-unscoped", argv)
        self.assertIn("--plan-only", argv)
        self.assertIn("--paths", argv)
        self.assertIn("src/A.cs", argv)
        self.assertIn("--deleted-paths", argv)
        self.assertIn("src/D.cs", argv)
        self.assertIn("123.0", argv)
        self.assertNotIn("--session", argv)

    def test_session_and_json_flags(self) -> None:
        argv = tc.build_verify_argv(self.root, self.changes, "sess-1", False, True, 1800.0)
        self.assertIn("--session", argv)
        i = argv.index("--session")
        self.assertEqual(argv[i + 1], "sess-1")
        self.assertIn("--format", argv)
        self.assertEqual(argv[argv.index("--format") + 1], "json")
        self.assertNotIn("--plan-only", argv)
        self.assertNotIn("--allow-unscoped", argv)


class BroadGuardTests(unittest.TestCase):
    def test_small_diff_allowed(self) -> None:
        self.assertIsNone(tc.broad_diff_reason(3, 40, False))

    def test_large_shared_tree_diff_refused(self) -> None:
        reason = tc.broad_diff_reason(149, 40, False)
        self.assertIsNotNone(reason)
        self.assertIn("--session", reason)

    def test_allow_broad_bypasses(self) -> None:
        self.assertIsNone(tc.broad_diff_reason(149, 40, True))


class MainDryRunTests(unittest.TestCase):
    def _make_root(self) -> Path:
        td = tempfile.TemporaryDirectory()
        root = Path(td.name)
        (root / "scripts").mkdir()
        (root / "scripts" / "verify-change.py").write_text("# marker\n", encoding="utf-8")
        self.addCleanup(td.cleanup)
        return root

    def test_dry_run_explicit_paths(self) -> None:
        root = self._make_root()
        (root / "src").mkdir()
        (root / "src" / "A.cs").write_text("x", encoding="utf-8")
        proc = subprocess.run(
            [sys.executable, str(MODULE_PATH), "--root", str(root),
             "--paths", "src/A.cs", "--plan", "--dry-run"],
            capture_output=True, text=True,
        )
        self.assertEqual(proc.returncode, 0, proc.stderr)
        payload = json.loads(proc.stdout)
        self.assertEqual(payload["existing"], ["src/A.cs"])
        self.assertTrue(any("verify-change.py" in a for a in payload["argv"]))
        self.assertIn("--plan-only", payload["argv"])

    def test_no_changes_refuses_without_full_run(self) -> None:
        root = self._make_root()
        # No git repo here, so git collection fails closed as GIT-COLLECT-FAILED (exit 2).
        proc = subprocess.run(
            [sys.executable, str(MODULE_PATH), "--root", str(root), "--plan"],
            capture_output=True, text=True,
        )
        self.assertEqual(proc.returncode, 2)
        self.assertIn("REFUSED", proc.stderr)

    def test_bad_root_refused(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            proc = subprocess.run(
                [sys.executable, str(MODULE_PATH), "--root", td, "--paths", "x.cs", "--dry-run"],
                capture_output=True, text=True,
            )
            self.assertEqual(proc.returncode, 2)
            self.assertIn("ROOT-UNRESOLVABLE", proc.stderr)


if __name__ == "__main__":
    unittest.main(verbosity=2)
