using System.Diagnostics;
using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Guard.Tests;

public class ActorHubGuardTests
{
    [Fact]
    public void Guard_script_exits_zero()
    {
        var repoRoot = FindRepoRoot();
        var script = Path.Combine(repoRoot, "scripts", "guard-actor-hub.py");
        Assert.True(File.Exists(script), "missing " + script);

        var (exit, stdout, stderr) = RunScript(script, repoRoot);
        Assert.True(exit == 0,
            $"guard failed exit={exit}\nstdout:\n{stdout}\nstderr:\n{stderr}");
        Assert.Contains("ACTOR-HUB GUARD OK", stdout, StringComparison.Ordinal);
    }

    [Fact]
    public void Guard_script_exits_nonzero_when_GameHooks_uses_Stats_Resolve()
    {
        var repoRoot = FindRepoRoot();
        var script = Path.Combine(repoRoot, "scripts", "guard-actor-hub.py");
        var fixture = Path.Combine(Path.GetTempPath(), "fusionrpg-hub-guard-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteOkSkeleton(fixture);
            // Bypass: damage-scale cache reads StatSystem only.
            File.WriteAllText(
                Path.Combine(fixture, "src", "FusionRpg.Injector", "GameHooks.cs"),
                "namespace X { class GameHooks { void Cache() { var f = Stats.Resolve(ctx); } } }\n");

            var (exit, stdout, stderr) = RunScript(script, fixture);
            Assert.True(exit != 0,
                $"expected fail exit, got 0\nstdout:\n{stdout}\nstderr:\n{stderr}");
            Assert.Contains("ACTOR-HUB GUARD FAILED", stderr, StringComparison.Ordinal);
            Assert.Contains("GameHooks", stderr, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(fixture, recursive: true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void DeployPlay_invokes_actor_hub_guard()
    {
        var repoRoot = FindRepoRoot();
        GuardWiring.AssertGuardReachableInItsOwningPhase(repoRoot, "actor-hub");
    }

    [Fact]
    public void Guard_rejects_aptitude_share_wired_into_the_unified_actor_sheet()
    {
        var repoRoot = FindRepoRoot();
        var script = Path.Combine(repoRoot, "scripts", "guard-actor-hub.py");
        var fixture = Path.Combine(Path.GetTempPath(), "fusionrpg-hub-guard-q1-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteOkSkeleton(fixture);
            // Regression fixture: the unified actor sheet silently gets the legacy share hook back.
            File.WriteAllText(
                Path.Combine(fixture, "src", "FusionRpg.Server", "UniqueActorHubCompose.cs"),
                "class UniqueActorHubCompose { void M() { ActorHubBootstrap.CreateDefault(aptitudeTuning: AptitudeTuningHub.Tuning, aptitudeAllocation: _ => allocation); EquippedBoundAtoms.X(); new AbsoluteAttributesSubsystem(); } }\n");

            var (exit, stdout, stderr) = RunScript(script, fixture);
            Assert.True(exit != 0, $"expected fail exit, got 0\nstdout:\n{stdout}\nstderr:\n{stderr}");
            Assert.Contains("unified-actor-aptitude-share", stderr, StringComparison.Ordinal);
            Assert.Contains("UniqueActorHubCompose", stderr, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(fixture, recursive: true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void Guard_rejects_share_wiring_in_world_turn_assault_and_missing_compose_file()
    {
        var repoRoot = FindRepoRoot();
        var script = Path.Combine(repoRoot, "scripts", "guard-actor-hub.py");
        var fixture = Path.Combine(Path.GetTempPath(), "fusionrpg-hub-guard-q1w-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteOkSkeleton(fixture);
            Directory.CreateDirectory(Path.Combine(fixture, "src", "FusionRpg.Data", "Sqlite"));
            File.WriteAllText(Path.Combine(fixture, "src", "FusionRpg.Data", "Sqlite", "RpgStore.WorldTurns.cs"),
                "class RpgStore { void WorldTurnHubInputsForUnlocked() { var x = new BattleHubInputs { Aptitude = commander + specimen }; } }\n");
            var (exit, stdout, stderr) = RunScript(script, fixture);
            Assert.True(exit != 0, $"expected fail exit, got 0\nstdout:\n{stdout}\nstderr:\n{stderr}");
            Assert.Contains("unified-actor-absolute-attributes", stderr, StringComparison.Ordinal);

            File.Delete(Path.Combine(fixture, "src", "FusionRpg.Server", "UniqueActorHubCompose.cs"));
            var (exit2, stdout2, stderr2) = RunScript(script, fixture);
            Assert.True(exit2 != 0, $"expected fail exit for missing compose, got 0\nstdout:\n{stdout2}\nstderr:\n{stderr2}");
            Assert.Contains("UniqueActorHubCompose.cs", stderr2, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(fixture, recursive: true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void Guard_rejects_player_scope_aura_cache_and_share_magnitude()
    {
        var repoRoot = FindRepoRoot();
        var script = Path.Combine(repoRoot, "scripts", "guard-actor-hub.py");
        var fixture = Path.Combine(Path.GetTempPath(), "fusionrpg-hub-guard-aura-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteOkSkeleton(fixture);
            File.WriteAllText(Path.Combine(fixture, "src", "FusionRpg.Server", "AuraRuntimeEndpoints.cs"),
                "class AuraRuntimeEndpoints { void M() { var cache = new ConcurrentDictionary<long, AuraRuntime>(); app.MapGroup(\"/api/aura-runtime\"); } }\n");
            var (exit, _, stderr) = RunScript(script, fixture);
            Assert.True(exit != 0, "player-scope aura cache/route must fail the guard");
            Assert.Contains("aura-actor-owned", stderr, StringComparison.Ordinal);

            WriteOkSkeleton(fixture);
            File.WriteAllText(Path.Combine(fixture, "src", "FusionRpg.Core", "Aura", "AuraMagnitude.cs"),
                "class AuraMagnitude { long Compute(double share, long pTheta) => (long)(share * pTheta); }\n");
            var (exit2, _, stderr2) = RunScript(script, fixture);
            Assert.True(exit2 != 0, "share/P(Theta) aura magnitude must fail the guard");
            Assert.Contains("aura-actor-owned", stderr2, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(fixture, recursive: true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void Guard_rejects_retired_Studio_actor_sheet_symbols_and_pack_reading()
    {
        var repoRoot = FindRepoRoot();
        var script = Path.Combine(repoRoot, "scripts", "guard-actor-hub.py");
        var fixture = Path.Combine(Path.GetTempPath(), "fusionrpg-hub-guard-w5-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteOkSkeleton(fixture);
            Directory.CreateDirectory(Path.Combine(fixture, "src", "FusionRpg.Server"));
            File.WriteAllText(Path.Combine(fixture, "src", "FusionRpg.Server", "OldSheet.cs"),
                "class OldSheet { void M() { StudioSheetEngine.Create(); app.MapPost(\"/api/studio/sessions/{id}/sheets\", handler); } }\n");
            var (exit, _, stderr) = RunScript(script, fixture);
            Assert.NotEqual(0, exit);
            Assert.Contains("studio-sheet-retired", stderr, StringComparison.Ordinal);
            Assert.Contains("OldSheet.cs", stderr, StringComparison.Ordinal);

            WriteOkSkeleton(fixture);
            Directory.CreateDirectory(Path.Combine(fixture, "src", "FusionRpg.Data", "Sqlite"));
            File.WriteAllText(Path.Combine(fixture, "src", "FusionRpg.Data", "Sqlite", "RpgStore.Bad.cs"),
                "class RpgStore { void M() { Exec(db, \"CREATE TABLE rpg_studio_sheets (id TEXT);\"); } }\n");
            var (exitTable, _, stderrTable) = RunScript(script, fixture);
            Assert.NotEqual(0, exitTable);
            Assert.Contains("rpg_studio_sheets", stderrTable, StringComparison.Ordinal);

            WriteOkSkeleton(fixture);
            Directory.CreateDirectory(Path.Combine(fixture, "src", "FusionRpg.Core", "StudioSheet"));
            File.WriteAllText(Path.Combine(fixture, "src", "FusionRpg.Core", "StudioSheet", "StudioKeepversePackLoader.cs"),
                "class StudioKeepversePackLoader { void M() { var x = Path.Combine(root, \"content\", \"sheet\"); var y = \"content\", \"world\", \"fill.v1.json\"; } }\n");
            var (exit2, _, stderr2) = RunScript(script, fixture);
            Assert.NotEqual(0, exit2);
            Assert.Contains("studio-sheet-retired", stderr2, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(fixture, recursive: true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void Guard_rejects_an_unbound_content_kind_and_vocabulary_mismatch()
    {
        var repoRoot = FindRepoRoot();
        var script = Path.Combine(repoRoot, "scripts", "guard-actor-hub.py");
        var fixture = Path.Combine(Path.GetTempPath(), "fusionrpg-hub-guard-w6-" + Guid.NewGuid().ToString("N"));
        try
        {
            WriteOkSkeleton(fixture);
            Directory.CreateDirectory(Path.Combine(fixture, "data", "tuning"));
            var attrs = string.Join(",", new[]
            {
                "Might","Fortitude","Vigor","Onslaught","Agility","Composure",
                "Pierce","Focus","Bulwark","Retribution","Precision","Ferocity",
            }.Select(id => $"{{\"id\":\"{id}\",\"posture\":\"Force\",\"labelKey\":\"keepverse.attribute.{id}\"}}"));
            File.WriteAllText(Path.Combine(fixture, "data", "tuning", "character-attributes.v1.json"),
                $"{{\"schemaVersion\":1,\"version\":1,\"baseScore\":1,\"creationPoints\":12,\"pointsPerLevel\":3,\"hpBase\":20,\"hpPerVigor\":2,\"newbieLevelCap\":20,\"hitSlope\":11,\"accuracyParity\":220,\"critResistParity\":250,\"attributes\":[{attrs}]}}");
            File.WriteAllText(Path.Combine(fixture, "data", "tuning", "content-binding-registry.v1.json"),
                "{\"schemaVersion\":1,\"profileId\":\"keepverse\",\"version\":1,\"absoluteAttributes\":[],\"kinds\":[{\"kind\":\"species\",\"producer\":\"x\",\"bindingRecord\":\"y\",\"actorPath\":\"z\",\"sheetSurface\":\"q\",\"paths\":[\"x\"],\"evidenceTests\":[\"x\"]}]}");
            var (exit, _, stderr) = RunScript(script, fixture);
            Assert.NotEqual(0, exit);
            Assert.Contains("content-binding", stderr, StringComparison.Ordinal);
            Assert.Contains("unbound content kind 'species'", stderr, StringComparison.Ordinal);
            Assert.Contains("missing runtimeConsumer", stderr, StringComparison.Ordinal);
            Assert.Contains("absolute-attribute vocabulary differs", stderr, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(fixture, recursive: true); } catch { /* temp */ }
        }
    }

    static void WriteOkSkeleton(string root)
    {
        void Write(string rel, string body)
        {
            var full = Path.Combine(root, "src", rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, body);
        }

        Write("FusionRpg.Server/AuraDerivedEndpoints.cs",
            "class AuraDerivedEndpoints { void M() { UniqueActorHubCompose.Build(); ActorSheetProjection.ProjectSheet(s, a); var composeKind = 1; } }\n");
        Write("FusionRpg.Server/UniqueActorHubCompose.cs",
            "class UniqueActorHubCompose { void M() { ActorHubBootstrap.CreateDefault(aptitudeTuning: null, aptitudeAllocation: null); EquippedBoundAtoms.X(); new AbsoluteAttributesSubsystem(); } }\n");
        Write("FusionRpg.Server/ActorSheetProjection.cs",
            "class ActorSheetProjection { void M() { UniqueActorHubCompose.Build(); ResolveDerivedWithContributions(); } }\n");
        Write("FusionRpg.Server/Program.cs",
            "class Program { void M() { BattleStatComposer.UseEquipment(EquippedBoundAtoms.SourceFromStore(s)); } }\n");
        Write("FusionRpg.Injector/Stats/EntityApply.cs",
            "class EntityApply { void M() { CheatState.ActorHub.Resolve(ctx); } }\n");
        Write("FusionRpg.Injector/GameHooks.cs",
            "class GameHooks { void M() { CheatState.ActorHub.Resolve(ctx); } }\n");
        Write("FusionRpg.Core/SimEngine.cs",
            "class SimEngine { void M() { ActorHub.Resolve(ctx); } }\n");
        Write("FusionRpg.Core/Stats/Derived/Subsystems/StatusDerivedSubsystem.cs",
            "class StatusDerivedSubsystem { void ContributeDerived() { if (string.IsNullOrWhiteSpace(mod.SourceId)) continue; } }\n");
        Write("FusionRpg.Server/AuraRuntimeEndpoints.cs",
            "class AuraRuntimeEndpoints { void M() { var g = app.MapGroup(\"/api/actors/{instanceId}/auras\"); } }\n");
        Write("FusionRpg.Core/Aura/AuraMagnitude.cs",
            "class AuraMagnitude { long Compute(int rung, int score) => rung * score; }\n");
        Write("FusionRpg.Server/AuraBindingProducer.cs",
            "class AuraBindingProducer { void M() { var owner = new OwnerScope(OwnerKind.UniqueActor, id); } }\n");
        Write("FusionRpg.Core/Aura/AuraContentCatalog.cs",
            "class AuraContentCatalog { void M() { var rows = Loaded(); } }\n");
        Write("FusionRpg.Server/Gates/ActionLoadoutService.cs",
            "class ActionLoadoutService { bool IsHeld(string id) => store.GetAction(id) is not null; }\n");
        Write("FusionRpg.Injector/CheatCommandRunner.cs",
            "class CheatCommandRunner { void EmitActorDerived() { InjectorStatusBridge.ResolveDerivedWithContributions(ptr, false); } }\n");
    }

    static (int Exit, string Stdout, string Stderr) RunScript(string script, string root)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "python",
            Arguments = $"\"{script}\" --root \"{root}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        return ExternalProcess.Run(psi, 60_000, "guard script timed out");
    }

    static string FindRepoRoot()
    {
        return KeepverseRoots.Core();
    }
}
