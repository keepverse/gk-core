#!/usr/bin/env python3
"""Unit tests for verify-change.py's content-addressed integrity verdict cache."""
from __future__ import annotations

import importlib.util
import os
import sys
import tempfile
import time
import unittest
from pathlib import Path

MODULE_PATH = Path(__file__).with_name("verify-change.py")
_LOAD = "_verify_change_impl"
spec = importlib.util.spec_from_file_location(_LOAD, MODULE_PATH)
assert spec and spec.loader
vc = importlib.util.module_from_spec(spec)
sys.modules[_LOAD] = vc
spec.loader.exec_module(vc)


class DigestTests(unittest.TestCase):
    def test_digest_is_stable_and_changes_with_content(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            scripts = root / "scripts"
            scripts.mkdir()
            f = scripts / "guard-x.py"
            f.write_text("print('v1')\n", encoding="utf-8")
            d1 = vc._integrity_inputs_digest(root)
            d2 = vc._integrity_inputs_digest(root)
            self.assertEqual(d1, d2)
            f.write_text("print('v2-changed')\n", encoding="utf-8")
            d3 = vc._integrity_inputs_digest(root)
            self.assertNotEqual(d1, d3)

    def test_digest_changes_when_a_csproj_appears(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            root = Path(td)
            (root / "scripts").mkdir()
            before = vc._integrity_inputs_digest(root)
            proj = root / "tests" / "X.Tests"
            proj.mkdir(parents=True)
            (proj / "X.Tests.csproj").write_text("<Project/>", encoding="utf-8")
            after = vc._integrity_inputs_digest(root)
            self.assertNotEqual(before, after)


class CacheScopeTests(unittest.TestCase):
    def test_planted_root_bypasses_cache(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            self.assertIsNone(vc._integrity_cache_marker_for(Path(td)))

    def test_kill_switch_disables_marker(self) -> None:
        old = os.environ.get("VERIFY_CHANGE_NO_INTEGRITY_CACHE")
        os.environ["VERIFY_CHANGE_NO_INTEGRITY_CACHE"] = "1"
        try:
            self.assertFalse(vc._integrity_cache_enabled())
            # Even the real root returns None when disabled.
            self.assertIsNone(vc._integrity_cache_marker_for(vc.REPO))
        finally:
            if old is None:
                os.environ.pop("VERIFY_CHANGE_NO_INTEGRITY_CACHE", None)
            else:
                os.environ["VERIFY_CHANGE_NO_INTEGRITY_CACHE"] = old

    def test_freshness_window(self) -> None:
        with tempfile.TemporaryDirectory() as td:
            marker = Path(td) / "x.ok"
            marker.write_text("ok", encoding="utf-8")
            self.assertTrue(vc._integrity_cache_fresh(marker))
            old = time.time() - vc.INTEGRITY_CACHE_TTL_SECONDS - 60
            os.utime(marker, (old, old))
            self.assertFalse(vc._integrity_cache_fresh(marker))
            self.assertFalse(vc._integrity_cache_fresh(Path(td) / "missing.ok"))


if __name__ == "__main__":
    unittest.main(verbosity=2)
