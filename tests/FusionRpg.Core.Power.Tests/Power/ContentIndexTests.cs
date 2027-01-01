using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
using System.Linq;
using System.Text.Json;
using FusionRpg.Contracts;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Expeditions;
using Xunit;

namespace FusionRpg.Core.Tests.Power;

/// <summary>
/// content-authoring (T2.3, spec-content-authoring.md §5). Values-unchanged, expedition inheritance,
/// and the serialization-safety proof the spec calls "the whole purpose of this wave."
/// </summary>
public class ContentIndexTests
{
    static BattleActorSetup Actor(string key, string side, int level = 5) => TestActors.Fighter(key, side, new ActorDefinition {
        SpeciesId = "test-species",
        TypeId = 10_001,
        Level = level,
        Hp = BattleRuleset.BaseHp(level),
        Atk = BattleRuleset.BaseAtk(level),
        Defense = BattleRuleset.BaseDefense(level),
    });

    // ---- values unchanged, unit renamed --------------------------------------------------------

    [Theory]
    [InlineData("rift-skirmish", 1)]
    [InlineData("rift-warband", 3)]
    [InlineData("rift-onslaught", 6)]
    [InlineData("rift-tyrant", 10)]
    public void Wave_ContentIndex_ValuesUnchanged(string waveId, int expected)
    {
        Assert.Equal(expected, WaveCatalog.Get(waveId).ContentIndex);
    }

    // ---- expedition inheritance — load-bearing, previously undocumented -------------------------

    [Fact]
    public void NonBossBattle_InheritsTheChainWavesContentIndex()
    {
        // scout-30m's wave chain is exactly ["rift-skirmish"] (ContentIndex=1) — every one of its
        // non-boss battles must resolve that wave and carry its index (spec-content-authoring.md §2.1).
        var squad = new[] { Actor("squad:0", "squad") };
        var resolution = ExpeditionResolver.Resolve("scout-30m", squad, seed: 5, elapsedTicks: 999);

        var battle = Assert.Single(resolution.Battles);
        Assert.False(battle.Boss);
        Assert.Equal("rift-skirmish", battle.Setup.WaveId);
        Assert.All(battle.Setup.Wave, enemy => Assert.Equal(1, enemy.Level));
    }

    [Fact]
    public void BossWave_Warpath20h_ResolvesRiftTyrantAtIndex10()
    {
        var squad = new[] { Actor("squad:0", "squad"), Actor("squad:1", "squad") };
        var resolution = ExpeditionResolver.Resolve("warpath-20h", squad, seed: 12, elapsedTicks: 999);

        var boss = Assert.Single(resolution.Battles, b => b.Boss);
        Assert.Equal("rift-tyrant", boss.Setup.WaveId);
        Assert.Equal(10, WaveCatalog.Get(boss.Setup.WaveId).ContentIndex);
        Assert.All(boss.Setup.Wave, enemy => Assert.Equal(10, enemy.Level));
    }

    // ---- serialization safety — F7, decisions.md:42 --------------------------------------------

    [Fact]
    public void BattleSetup_HashesByteIdentical_ClampedVsExactElapsed()
    {
        // Same proof shape WaveCDRegressionLockTests already uses for this exact tier — re-asserted
        // here because T2.3's rename is the change that could have broken it.
        var squad = new[] { Actor("squad:0", "squad") };
        var exact = ExpeditionResolver.Resolve("scout-30m", squad, seed: 5, elapsedTicks: 6);
        var over = ExpeditionResolver.Resolve("scout-30m", squad, seed: 5, elapsedTicks: 999);

        Assert.Equal(JsonSerializer.Serialize(exact), JsonSerializer.Serialize(over));
    }
}
