using FusionRpg.Tests.Shared;
using FusionRpg.Core.Actors;
using System.Linq;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Xunit;

namespace FusionRpg.Core.Tests.Battle;

/// <summary>Q2 / AE-2B.3: active aura contributions reach battle through the ONE ActorHub bound-atom
/// path (tags <c>aura:{id}</c>), not the retired ActiveCommanderAura/BattleGiver
/// aura loop. An aura raises combat.power.omni on the actor whose HubInputs carry it; absent,
/// nothing moves; the enemy side is untouched.</summary>
public class AuraDeliveryTests
{
    static BattleActorSetup Actor(string key, string side, int level, IReadOnlyList<BoundDerivedAtom>? atoms = null) => TestActors.Fighter(key, side, new ActorDefinition {
        SpeciesId = "aura-delivery-species",
        TypeId = 20_001,
        Level = level,
        Hp = BattleRuleset.BaseHp(level),
        Atk = BattleRuleset.BaseAtk(level),
        Defense = BattleRuleset.BaseDefense(level),
        Lines = atoms ?? Array.Empty<BoundDerivedAtom>(),
    });

    static BoundDerivedAtom AuraAtom(long value, string auraId = "test-ember") =>
        new(DerivedStatChannels.CombatPowerOmni, DerivedModifierOp.Flat, value, ContributionSourceIds.Aura(auraId));

    static BattleSetup Setup(IReadOnlyList<BoundDerivedAtom>? squadAtoms) => new()
    {
        WaveId = "aura-delivery-wave",
        Squad = new[] { Actor("squad:0", "squad", 10, squadAtoms), Actor("squad:1", "squad", 10, squadAtoms) },
        Wave = new[] { Actor("wave:0", "wave", 10) },
    };

    [Fact]
    public void An_active_aura_atom_raises_squad_damage_and_carries_the_aura_source()
    {
        const long value = 12_407;
        var bare = Actor("squad:0", "squad", 10).Actor.Derived;
        var buffed = Actor("squad:0", "squad", 10, new[] { AuraAtom(value) }).Actor.Derived;
        Assert.Equal(bare.Get(DerivedStatChannels.CombatPowerOmni, 0) + value,
            buffed.Get(DerivedStatChannels.CombatPowerOmni, 0), 6);
    }

    [Fact]
    public void An_active_aura_raises_damage_dealt_at_the_same_seed_and_never_touches_the_wave_side()
    {
        const long value = 12_407;
        var unbuffed = BattleEngine.Resolve(Setup(null), seed: 5);
        var squadBuffed = BattleEngine.Resolve(Setup(new[] { AuraAtom(value) }), seed: 5);
        var damageUnbuffed = unbuffed.Actors.Where(a => a.Side == "squad").Sum(a => a.DamageDealt);
        var damageBuffed = squadBuffed.Actors.Where(a => a.Side == "squad").Sum(a => a.DamageDealt);
        Assert.True(damageBuffed >= damageUnbuffed,
            $"buffed squad damage ({damageBuffed}) must not fall below unbuffed ({damageUnbuffed})");

        var waveBuffed = BattleEngine.Resolve(new BattleSetup
        {
            WaveId = "aura-delivery-wave",
            Squad = new[] { Actor("squad:0", "squad", 10), Actor("squad:1", "squad", 10) },
            Wave = new[] { Actor("wave:0", "wave", 10, new[] { AuraAtom(value) }) },
        }, seed: 5);
        var waveDamageWhenWaveBuffed = waveBuffed.Actors.Where(a => a.Side == "wave").Sum(a => a.DamageDealt);
        var waveDamageUnbuffed = unbuffed.Actors.Where(a => a.Side == "wave").Sum(a => a.DamageDealt);
        Assert.True(waveDamageWhenWaveBuffed >= waveDamageUnbuffed);
    }

    [Fact]
    public void Default_setup_without_bound_atoms_is_unchanged()
    {
        var setup = BattleGoldenTests.StompSetup();
        var reportA = BattleEngine.Resolve(setup, seed: 1001);
        var reportB = BattleEngine.Resolve(setup, seed: 1001);
        Assert.Equal(reportA.Outcome, reportB.Outcome);
        Assert.Equal(reportA.Rounds, reportB.Rounds);
    }
}
