using System.Diagnostics;
using FusionRpg.Core.Creatures.Generation;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Data;
using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Data.Tests;

/// <summary>
/// T4.6's own CLI-level acceptance line: "a stale generated tree refuses." A real, cold run of
/// `gk-forge/tools/CreatureSpeciesImport` as a genuinely separate process, the same pattern
/// `AtomImporter.Tests`' `RealColdProcessTests.cs` already established — `SpeciesImportStoreTests.cs`
/// covers the DAL half (`RpgStore.ImportSpecies`) directly; this covers the pre-flight only the CLI
/// itself runs.
///
/// <para><b>Why the apphost and not `dotnet run` (2026-09-12):</b> this test used to launch
/// `dotnet run --no-restore --no-build`, which needs a prebuilt tool. Nothing in the build or CI ever
/// built `CreatureSpeciesImport` — it was referenced by no test project and CI had no `dotnet build`
/// step — so from a clean checkout the tool apphost did not exist and both tests failed with
/// "cannot find the file specified". It only ever passed where the tool happened to have been built
/// by hand. The test project now references the tool, so the test host's own build produces the
/// apphost beside the test dll, and the test launches it directly. That also removes the old
/// 3-attempt retry: the retry guarded an implicit-build MSB3026/MSB3027 file-lock race, and with no
/// `dotnet run` there is no build to race (the `--no-build` form could never produce that failure
/// anyway, so the retry was dead code). It remains a separate process with its own statics and
/// composition root — the cold-process property this test exists for is unchanged.</para>
/// </summary>
[Trait("Category", "DiskSemantics")]
[Trait("VerificationId", "data.species-import-cli")]
public class CreatureSpeciesImportCliTests : IDisposable
{
    readonly string _dbDir;

    public CreatureSpeciesImportCliTests()
    {
        _dbDir = Path.Combine(Path.GetTempPath(), "fusionrpg-species-import-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dbDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dbDir, recursive: true); } catch { /* temp dir */ }
    }

    /// <summary>
    /// Launches the tool apphost the test host's own build produced (see the class doc). Drains both
    /// streams asynchronously: the sequential `StandardOutput.ReadToEnd()` then
    /// `StandardError.ReadToEnd()` before `WaitForExit` that this file once used is the classic .NET
    /// process-redirection deadlock — if the child fills its stderr pipe buffer while the parent is
    /// still blocked reading stdout, both stall forever (reproduced for real 2026-09-06 in a
    /// 17-minute run that never finished). The working directory must be the repo root: the tool's own
    /// <c>FindUp("data", ...)</c> walks up from it, so the test exercises that real default.
    /// </summary>
    static (int ExitCode, string Stdout, string Stderr) Run(string repoRoot, string args)
    {
        var psi = ToolStartInfo(repoRoot, args);

        var stdout = new System.Text.StringBuilder();
        var stderr = new System.Text.StringBuilder();
        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        // Sized from measurement, not guesswork (2026-09-12): this launches a real cold process that
        // imports the real committed tree, so its runtime scales with disk/CPU contention. Measured
        // ~3.5s isolated, but 31s and 41.5s inside a full-suite run while this machine had four
        // concurrent agent streams (CPU ~79%) — roughly a 12x inflation. The old 60s cap sat just
        // above that, so a slightly heavier run failed intermittently at full-suite scale while
        // passing in isolation. 300s keeps ~7x headroom over the measured worst case (and stays well
        // under the 10min per-test cap in test.runsettings); it still fails with a name, never hangs.
        var exited = proc.WaitForExit(300_000);
        Assert.True(exited, "CreatureSpeciesImport did not exit within 300s");
        // Drains any output still in flight after the process handle reports exited — otherwise a
        // race can read a truncated tail (WaitForExit(int) does not itself guarantee the async
        // stream callbacks have all fired yet).
        proc.WaitForExit();

        return (proc.ExitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>
    /// The tool the test project references, resolved from the test's own output directory. Prefer the
    /// apphost — a true standalone executable, exactly what a deploy runs — and fall back to
    /// <c>dotnet &lt;dll&gt;</c> on hosts that do not emit one. Neither path builds.
    /// </summary>
    static ProcessStartInfo ToolStartInfo(string repoRoot, string args)
    {
        var dir = AppContext.BaseDirectory;
        var apphost = Path.Combine(dir, OperatingSystem.IsWindows() ? "CreatureSpeciesImport.exe" : "CreatureSpeciesImport");
        var dll = Path.Combine(dir, "CreatureSpeciesImport.dll");

        Assert.True(File.Exists(apphost) || File.Exists(dll),
            $"CreatureSpeciesImport was not built beside the test dll ({dir}); the test project's ProjectReference should have produced it");

        return File.Exists(apphost)
            ? new ProcessStartInfo { FileName = apphost, Arguments = args, WorkingDirectory = repoRoot, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false }
            : new ProcessStartInfo { FileName = "dotnet", Arguments = $"\"{dll}\" {args}", WorkingDirectory = repoRoot, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    }

    // Two species of this suite's own, so neither the roster nor a rebalance of it can turn these red.
    const string FixtureAnchors = """
        [
          { "speciesId": "FixtureSentinel", "side": "plant", "gameTypeId": 1, "family": ["fixture"],
            "aptitudePrimary": "Onslaught", "aptitudeSecondary": "none", "attackTempo": "quick", "basis": "observed",
            "deployMode": "PlantAvatar", "elementPrimary": "earth", "elementSecondary": "none", "posture": "Force",
            "pure": true, "rank": "fused", "rarity": "fused", "reach": "long", "resourceProfile": ["hp", "stamina"],
            "targetPreference": "frontline", "threatBand": "nuisance", "acquisition": ["Summonable"], "traits": [],
            "variants": ["normal", "mutated", "corrupted"] },
          { "speciesId": "FixtureRaider", "side": "zombie", "gameTypeId": 2, "family": ["fixture"],
            "aptitudePrimary": "Onslaught", "aptitudeSecondary": "none", "attackTempo": "quick", "basis": "observed",
            "deployMode": "PlantAvatar", "elementPrimary": "earth", "elementSecondary": "none", "posture": "Force",
            "pure": true, "rank": "fused", "rarity": "fused", "reach": "long", "resourceProfile": ["hp", "stamina"],
            "targetPreference": "frontline", "threatBand": "nuisance", "acquisition": ["Summonable"], "traits": [],
            "variants": ["normal", "mutated", "corrupted"] }
        ]
        """;

    /// <summary>Writes the two anchors and the generated tree the tool would derive from them, and
    /// returns the arguments that point the tool at both. The tuning revisions are the tool's own.</summary>
    string FixtureTree(out string generatedDir)
    {
        var seedDir = Directory.CreateDirectory(Path.Combine(_dbDir, "anchors")).FullName;
        generatedDir = Directory.CreateDirectory(Path.Combine(_dbDir, "generated")).FullName;
        File.WriteAllText(Path.Combine(seedDir, "fixture.json"), FixtureAnchors);

        static string Tuning(string file) =>
            File.ReadAllText(Path.Combine(KeepverseRoots.Core(), "data", "tuning", file));
        var aptitudes = AptitudeTuningLoader.Parse(Tuning("aptitudes.v2.json"));
        var power = PowerTuningLoader.Parse(Tuning("power-scale.v2.json"));
        var shape = CreatureShapeTuningLoader.Parse(Tuning("creature-shape.v1.json"));
        var threat = CreatureThreatTuningLoader.Parse(Tuning("creature-threat.v1.json"));
        foreach (var anchor in AnchorRowReader.ReadAll(FixtureAnchors))
            File.WriteAllText(Path.Combine(generatedDir, anchor.SpeciesId + ".json"),
                ConcreteSpeciesSerializer.Canonical(SpeciesExpander.Expand(anchor, aptitudes, power, shape, threat)));

        return $"--seed \"{seedDir}\" --out \"{generatedDir}\" --db \"{_dbDir}\"";
    }

    IReadOnlyList<string> ImportedSpecies()
    {
        var store = new RpgStore(_dbDir);
        store.Init();
        return store.ListSpeciesIds().OrderBy(id => id, StringComparer.Ordinal).ToList();
    }

    [Fact]
    public void A_generated_tree_that_matches_its_anchors_is_imported()
    {
        var args = FixtureTree(out _);

        var (exitCode, stdout, stderr) = Run(FindRepoRoot(), args);

        Assert.True(exitCode == 0, $"expected exit 0, got {exitCode}\nstdout:\n{stdout}\nstderr:\n{stderr}");
        Assert.Contains("written", stdout, StringComparison.Ordinal);
        Assert.Equal(new[] { "FixtureRaider", "FixtureSentinel" }, ImportedSpecies());
    }

    [Fact]
    public void One_stale_generated_file_refuses_the_whole_import_and_writes_nothing()
    {
        var args = FixtureTree(out var generatedDir);
        File.WriteAllText(Path.Combine(generatedDir, "FixtureRaider.json"), "{\"stale\":true}\n");

        var (exitCode, _, stderr) = Run(FindRepoRoot(), args);

        Assert.Equal(1, exitCode);
        Assert.Contains("1 species stale", stderr, StringComparison.Ordinal);
        Assert.Contains("FixtureRaider", stderr, StringComparison.Ordinal);
        Assert.Empty(ImportedSpecies()); // the matching species was not written either
    }

    /// <summary>The one test here that judges the shipped roster, not the tool. It belongs to the release
    /// gate (owner ruling 2026-12-31): a roster that is behind its generator says nothing about a code
    /// change, so the dev loop never runs it.</summary>
    [Fact(Skip = "QUARANTINE 2026-12-31 session test-case-map k7m2: the committed species corpus is 864 rows behind CreatureSpeciesGen. A standalone regeneration makes THIS import pass but breaks three Core admission/plantability tests that pin the old out-of-play/rarity marks (enumvalue261 etc.), so corpus refresh + admission marks must land TOGETHER in the species/content lane. Owner: species/content lane. OWNER RULING 2026-12-31 (final): leave the PvZ Fusion species corpus broken as-is — a species redesign is planned, so do NOT invest in a coordinated corpus+admission refresh; this roster test is expected to be deleted or replaced by the redesign rather than re-enabled. The two fixture tool tests above stay active.")]
    [Trait("Category", "ContentVerdict")]
    public void The_shipped_roster_is_importable()
    {
        var (exitCode, stdout, stderr) = Run(FindRepoRoot(), $"--db \"{_dbDir}\"");

        Assert.True(exitCode == 0, $"expected exit 0, got {exitCode}\nstdout:\n{stdout}\nstderr:\n{stderr}");
        Assert.NotEmpty(ImportedSpecies());
    }

    static string FindRepoRoot()
    {
        return KeepverseRoots.Core();
    }
}
