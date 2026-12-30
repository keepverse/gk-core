using System.Diagnostics;
using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Guard.Tests;

/// <summary>
/// The docs and assistant-config boundary (verification-boundaries.v1.json
/// <c>docs-and-assistant-config</c>). Before it existed every docs/** and .claude/** path was
/// refused with VERIFICATION BOUNDARY MISSING, so a change to a standard or a skill had no
/// verification path at all (creative-mode.md §8.5). These assert the mapping contract: the path
/// resolves to its owner and every Markdown path gets the file-scoped doc-citation audit. They never
/// assert how many checks are selected.
/// </summary>
[Trait("VerificationId", "guard.doc-boundary")]
public sealed class DocBoundaryTests
{
    private static string RepoRoot()
    {
        return KeepverseRoots.Core();
    }

    /// <summary>
    /// Runs the Python planner for one or more paths. The PowerShell form took `-Paths a,b` as a
    /// PowerShell ARRAY, whereas argparse takes space-separated values; the interpreter and the script
    /// are named here rather than passed in, so a caller supplies only flags.
    ///
    /// The three doc/assistant-config paths share ONE planner process on purpose (archaeology Wave A,
    /// 2026-12-31): every invocation pays the registry-integrity pre-check and a full plan build, and
    /// the assertions read the same combined plan output. The old per-path Theory spawned three
    /// identical planners and dominated this class's wall time.
    /// </summary>
    private static (int Exit, string Stdout, string Stderr) Plan(params string[] paths)
    {
        var joinedPaths = string.Join(' ', paths);
        var psi = new ProcessStartInfo
        {
            FileName = "python",
            Arguments = $"scripts/verify-change.py --paths {joinedPaths} --allow-unscoped --plan-only",
            WorkingDirectory = RepoRoot(),
            CreateNoWindow = true
        };
        return ExternalProcess.Run(psi, 300_000, "verify-change.py plan timed out");
    }

    [Fact]
    public void Doc_and_assistant_config_paths_resolve_to_their_boundary_and_citation_audit()
    {
        string[] paths =
        {
            "docs/PRINCIPLES.md",
            ".claude/skills/creative-mode/SKILL.md",
            "AGENTS.md",
        };

        // One planner process plans the whole group; the combined output lists every path's checks.
        var (exit, stdout, stderr) = Plan(paths);

        Assert.True(exit == 0,
            $"plan failed for [{string.Join(", ", paths)}] exit={exit}\nstdout:\n{stdout}\nstderr:\n{stderr}");
        Assert.Contains("docs-and-assistant-config", stdout, StringComparison.Ordinal);
        foreach (var path in paths)
        {
            Assert.Contains($"doc-citations: {path}", stdout, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_more_specific_doc_owner_still_wins_over_the_broad_docs_boundary()
    {
        // docs/architecture/power/** has its own owner; the broad docs/** row must not capture it.
        var (exit, stdout, stderr) = Plan("docs/architecture/power/ssot-power-scale.md");

        Assert.True(exit == 0, $"plan failed exit={exit}\nstdout:\n{stdout}\nstderr:\n{stderr}");
        Assert.Contains("power-ssot-doc", stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("-> docs-and-assistant-config", stdout, StringComparison.Ordinal);
    }
}
