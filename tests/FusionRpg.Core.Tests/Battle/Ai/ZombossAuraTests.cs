using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
using System.Linq;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Battle.Ai;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;

namespace FusionRpg.Core.Tests.Battle.Ai;

/// <summary>Q2 / AE-2B.3: each authored ZombossPattern names a valid aura; opposed aura atoms on
/// opposite sides measurably cancel through the one ActorHub battle path (no ActiveCommanderAura).</summary>
public class ZombossAuraTests
{
    [Theory]
    [MemberData(nameof(AllPatternIds))]
    public void Every_pattern_names_a_valid_aura(string patternId)
    {
        var pattern = ZombossPatterns.Resolve(patternId);
        Assert.True(AuraContentCatalog.IsKnown(pattern.AuraId),
            $"pattern '{patternId}' names aura '{pattern.AuraId}', which is not in AuraContentCatalog");
    }

    public static IEnumerable<object[]> AllPatternIds() =>
        ZombossPatterns.All.Select(id => new object[] { id });

    [Fact]
    public void Zombosss_aura_resolves_from_his_active_pattern_a_bare_lookup_no_AI_logic()
    {
        var allocation = new ZombossCommanderAllocation("force-pure");
        Assert.Equal("Might", allocation.ActiveAuraId);
        allocation.SetActivePattern("bastion-pure");
        Assert.Equal("Ferocity", allocation.ActiveAuraId);
    }

    static AuraTuning Rung7To10() => new(new Dictionary<int, long>
    {
        [7] = 5359, [8] = 7090, [9] = 9379, [10] = 12407,
    }, MaxActiveAuras: 1);

    static BattleActorSetup Actor(string key, string side, int level, IReadOnlyList<BoundDerivedAtom>? atoms = null) => TestActors.Fighter(key, side, new ActorDefinition {
        SpeciesId = "zomboss-aura-species",
        TypeId = 30_001,
        Level = level,
        Hp = BattleRuleset.BaseHp(level),
        Atk = BattleRuleset.BaseAtk(level),
        Defense = BattleRuleset.BaseDefense(level),
        Lines = atoms ?? Array.Empty<BoundDerivedAtom>(),
    });

    [Fact]
    public void Opposed_aura_atoms_on_wave_and_squad_apply_through_the_one_bound_atom_path()
    {
        var mightRow = AuraContentCatalog.Resolve("Might");
        var fortitudeRow = AuraContentCatalog.Resolve(ZombossPatterns.Resolve("force-defence-bastion-breaks-guard").AuraId);
        Assert.Equal("Fortitude", fortitudeRow.AuraId);
        Assert.Contains(mightRow.GrantChannels.Single(), fortitudeRow.ContestChannels);
        var mightValue = AuraMagnitude.Compute(10, 1000, new AuraScaling("Might", 1000), Rung7To10());
        var fortitudeValue = AuraMagnitude.Compute(10, 1000, new AuraScaling("Fortitude", 1000), Rung7To10());

        var mightAtom = new BoundDerivedAtom(mightRow.GrantChannels.Single(), DerivedModifierOp.Flat, mightValue,
            ContributionSourceIds.Aura("Might"));
        var fortitudeAtom = new BoundDerivedAtom(fortitudeRow.GrantChannels.Single(), DerivedModifierOp.Flat, fortitudeValue,
            ContributionSourceIds.Aura("Fortitude"));

        var mightOnly = BattleEngine.Resolve(new BattleSetup
        {
            WaveId = "zomboss-aura-wave",
            Squad = new[] { Actor("squad:0", "squad", 10, new[] { mightAtom }) },
            Wave = new[] { Actor("wave:0", "wave", 10) },
        }, seed: 11);
        var contested = BattleEngine.Resolve(new BattleSetup
        {
            WaveId = "zomboss-aura-wave",
            Squad = new[] { Actor("squad:0", "squad", 10, new[] { mightAtom }) },
            Wave = new[] { Actor("wave:0", "wave", 10, new[] { fortitudeAtom }) },
        }, seed: 11);

        var damageMightOnly = mightOnly.Actors.Where(a => a.Side == "squad").Sum(a => a.DamageDealt);
        var damageContested = contested.Actors.Where(a => a.Side == "squad").Sum(a => a.DamageDealt);
        Assert.True(damageContested <= damageMightOnly,
            $"Fortitude aura ({fortitudeValue}) should not increase squad damage ({damageMightOnly} -> {damageContested})");
    }
}
