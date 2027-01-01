"""Contract tests for `gk-core/scripts/guard-repo-boundary.py`: the pinned graph (B1) and the host ban (B2)."""

from __future__ import annotations

import importlib.util
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
SCRIPT = REPO / "scripts" / "guard-repo-boundary.py"

_spec = importlib.util.spec_from_file_location("guard_repo_boundary", SCRIPT)
guard = importlib.util.module_from_spec(_spec)
sys.modules["guard_repo_boundary"] = guard
_spec.loader.exec_module(guard)

CSPROJ = ('<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n'
          '    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n'
          '  <ItemGroup>\n{items}\n  </ItemGroup>\n</Project>\n')


def build(root: Path, *, refs=None, extra_item="", sources=None, drop_project=None,
          csproj_override=None) -> Path:
    refs = refs or {}
    for project, allowed in guard.ALLOWED_GRAPH.items():
        if project == drop_project:
            continue
        directory = root / "src" / project
        directory.mkdir(parents=True, exist_ok=True)
        items = "\n".join(f'    <ProjectReference Include="..\\{r}\\{r}.csproj" />'
                          for r in refs.get(project, allowed))
        extra = f"\n    {extra_item}" if extra_item else ""
        text = (csproj_override or {}).get(project) or CSPROJ.format(items=items + extra)
        (directory / f"{project}.csproj").write_text(text, encoding="utf-8")
    for rel, body in (sources or {}).items():
        path = root / rel
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(body, encoding="utf-8")
    return root


def ids(findings) -> set[str]:
    return {f.split(" ", 1)[0] for f in findings}


class CliSurface(unittest.TestCase):
    def test_help_names_the_replacement(self) -> None:
        proc = subprocess.run([sys.executable, str(SCRIPT), "--help"],
                              capture_output=True, text=True, timeout=300)
        self.assertEqual(proc.returncode, 0)
        self.assertIn("guard-repo-boundary.py", proc.stdout)



class ExitCodeVocabulary(unittest.TestCase):
    def test_the_vocabulary_is_closed(self) -> None:
        self.assertEqual({guard.EXIT_OK, guard.EXIT_FAILED}, {0, 1})

    def test_the_real_tree_passes(self) -> None:
        got = guard.check(REPO)
        self.assertEqual("OK", got["verdict"], got["findings"][:5])

    def test_a_violation_fails(self) -> None:
        with tempfile.TemporaryDirectory(prefix="rb-") as tmp:
            root = build(Path(tmp), refs={"FusionRpg.Core": ["FusionRpg.Data"]})
            self.assertEqual("FAIL", guard.check(root)["verdict"])


class B1ThePinnedGraph(unittest.TestCase):
    def _ids(self, **kwargs) -> set[str]:
        with tempfile.TemporaryDirectory(prefix="rb-b1-") as tmp:
            return ids(guard.check(build(Path(tmp), **kwargs))["findings"])

    def test_the_shipped_graph_passes(self) -> None:
        self.assertEqual("OK", guard.check(REPO)["verdict"])

    def test_an_out_of_graph_edge_is_reported(self) -> None:
        self.assertIn("B1", self._ids(refs={"FusionRpg.Core": ["FusionRpg.Data"]}))

    def test_a_zero_edge_project_may_not_have_edges(self) -> None:
        # Contracts is the root of the graph: an edge from it is a cycle, which is the whole point of
        # pinning it to nothing.
        self.assertIn("B1", self._ids(refs={"FusionRpg.Contracts": ["FusionRpg.Data"]}))

    def test_a_missing_project_is_a_finding_not_a_crash(self) -> None:
        self.assertIn("B1", self._ids(drop_project="FusionRpg.CheatCore"))

    def test_the_graph_is_the_shape_it_claims_to_be(self) -> None:
        # Not a count: the EDGES are a contract. Data may not reach Server, Server may not reach the
        # Injector, and Contracts may reach nothing. Asserting the pairs is what stops a later edit
        # from quietly widening the graph in the same commit that changes the guard.
        graph = guard.ALLOWED_GRAPH
        self.assertEqual((), graph["FusionRpg.Contracts"])
        for project, allowed in graph.items():
            self.assertNotIn("FusionRpg.Server", allowed, f"{project} must not depend on Server")
            self.assertNotIn(project, allowed, f"{project} must not depend on itself")
        for project in ("FusionRpg.Data", "FusionRpg.Server"):
            self.assertIn("FusionRpg.Core", graph[project])


class B2NoHostAssemblyAnywhere(unittest.TestCase):
    def _ids(self, **kwargs) -> set[str]:
        with tempfile.TemporaryDirectory(prefix="rb-b2-") as tmp:
            return ids(guard.check(build(Path(tmp), **kwargs))["findings"])

    def test_a_host_using_is_reported(self) -> None:
        self.assertIn("B2", self._ids(
            sources={"src/FusionRpg.Server/Rogue.cs": "using UnityEngine;\nclass R {}\n"}))

    def test_a_host_package_reference_is_reported(self) -> None:
        self.assertIn("B2", self._ids(extra_item='<PackageReference Include="HarmonyLib" />'))

    def test_a_host_assembly_reference_is_reported(self) -> None:
        self.assertIn("B2", self._ids(extra_item='<Reference Include="0Harmony" />'))

    def test_every_host_pattern_is_checked(self) -> None:
        # A closed vocabulary the code owns, so a literal is the right assertion here.
        for pattern in ("UnityEngine", "Il2Cpp", "MelonLoader", "BepInEx", "HarmonyLib", "0Harmony"):
            with self.subTest(pattern=pattern):
                self.assertIn("B2", self._ids(sources={
                    f"src/FusionRpg.Core/R.cs": f"using {pattern};\nclass R {{}}\n"}))

    def test_a_using_inside_a_COMMENT_is_still_flagged(self) -> None:
        # Raw-text scanning, deliberately. B2 asks "does this file name a host namespace", and
        # narrowing the scan would let a real reference hide behind a comment. This test exists so a
        # future reader does not "fix" it.
        self.assertIn("B2", self._ids(
            sources={"src/FusionRpg.Core/Note.cs": "// using MelonLoader;\nclass N {}\n"}))

    def test_a_word_that_merely_CONTAINS_a_pattern_is_not_flagged(self) -> None:
        # The other side of the same rule, so the over-match above cannot become a blanket match.
        self.assertNotIn("B2", self._ids(
            sources={"src/FusionRpg.Core/Note.cs": "// see usingUnityEngineHelpers\nclass N {}\n"}))

    def test_the_matching_folds_case(self) -> None:
        self.assertIn("B2", self._ids(
            sources={"src/FusionRpg.Core/Note.cs": "using unityengine;\nclass N {}\n"}))

    def test_a_namespaced_csproj_is_still_read(self) -> None:
        # PowerShell's `//ProjectReference` matches no namespaced element, so such a csproj yielded NO
        # references and B1 passed vacuously. The port matches the local tag name.
        namespaced = CSPROJ.format(
            items='    <ProjectReference Include="..\\FusionRpg.Data\\FusionRpg.Data.csproj" />'
        ).replace("<Project ", '<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003" ')
        with tempfile.TemporaryDirectory(prefix="rb-b2-") as tmp:
            root = build(Path(tmp), csproj_override={"FusionRpg.Core": namespaced})
            self.assertIn("B1", ids(guard.check(root)["findings"]))

    def test_a_malformed_csproj_is_a_named_refusal(self) -> None:
        with tempfile.TemporaryDirectory(prefix="rb-b2-") as tmp:
            root = build(Path(tmp), csproj_override={"FusionRpg.Core": "<Project><ItemGroup></Project>"})
            with self.assertRaises(guard.Refusal) as caught:
                guard.check(root)
            self.assertEqual("CSPROJ-NOT-XML", caught.exception.reason)

    def test_every_reported_path_is_repo_relative_and_exists(self) -> None:
        # The original embedded an ABSOLUTE path, so its B2 output carried the machine's own temp
        # directory into a CI log while B1 was repo-relative. Existence is the sharp claim.
        with tempfile.TemporaryDirectory(prefix="rb-b2-") as tmp:
            root = build(Path(tmp), sources={
                "src/FusionRpg.Server/Rogue.cs": "using UnityEngine;\nclass R {}\n"})
            found = [f for f in guard.check(root)["findings"] if f.startswith("B2 ")]
            self.assertTrue(found)
            for finding in found:
                named = finding.split(" ", 2)[1].rstrip(":").split(":", 1)[0]
                with self.subTest(named=named):
                    self.assertFalse(Path(named).is_absolute(), "B2's path must be repo-relative")
                    self.assertTrue((root / named).is_file())


class JsonEnvelope(unittest.TestCase):
    KEYS = {"guard", "verdict", "findings", "findings_by_check"}

    def test_the_key_set_is_the_same_on_both_paths(self) -> None:
        with tempfile.TemporaryDirectory(prefix="rb-json-") as tmp:
            good = build(Path(tmp) / "ok")
            bad = build(Path(tmp) / "bad", refs={"FusionRpg.Core": ["FusionRpg.Data"]})
            for root, verdict in ((good, "OK"), (bad, "FAIL")):
                with self.subTest(verdict=verdict):
                    proc = subprocess.run(
                        [sys.executable, str(SCRIPT), "--root", str(root), "--json"],
                        capture_output=True, text=True, timeout=1800)
                    self.assertEqual(self.KEYS, set(json.loads(proc.stdout)))
                    self.assertEqual(verdict, json.loads(proc.stdout)["verdict"])

    def test_the_check_vocabulary_is_closed(self) -> None:
        # A literal is right here: B1/B2 is a vocabulary the code owns and a human changes.
        with tempfile.TemporaryDirectory(prefix="rb-json-") as tmp:
            root = build(Path(tmp), refs={"FusionRpg.Core": ["FusionRpg.Data"]},
                         sources={"src/FusionRpg.Server/R.cs": "using UnityEngine;\nclass R {}\n"})
            got = guard.check(root)
            self.assertEqual({"B1", "B2"}, set(got["findings_by_check"]))
            self.assertEqual(sum(got["findings_by_check"].values()), len(got["findings"]))



if __name__ == "__main__":
    unittest.main()
