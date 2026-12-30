using FusionRpg.Core.Aura;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Stats.Derived;
using Xunit;

namespace FusionRpg.Core.Tests.Aura;

/// <summary>Q2 / AE-2B.3: active auras become bound derived atoms with GG-49 source id aura:{id},
/// even channel split, and absolute-score values; unknown ids fail closed.</summary>
public class AuraContributionReaderTests
{
    static AuraTuning Rung7To10() => new(new Dictionary<int, long>
    {
        [7] = 5359, [8] = 7090, [9] = 9379, [10] = 12407,
    }, MaxActiveAuras: 1);

    static CharacterAttributeState State(int might, int onslaught)
    {
        var scores = CharacterAttributeIds.All.ToDictionary(id => id, _ => 1, StringComparer.Ordinal);
        scores["Might"] = might;
        scores["Onslaught"] = onslaught;
        return new CharacterAttributeState
        {
            InstanceId = "a", Scores = scores, UnspentPoints = 0, HpCurrent = 20, HpMax = 20, Revision = 1,
        };
    }

    [Fact]
    public void Active_Might_emits_one_bound_atom_with_aura_source_and_absolute_score_value()
    {
        var state = State(might: 5, onslaught: 1);
        var atoms = AuraContributionReader.BoundAtomsFor(1, state, new[] { "Might" }, Rung7To10());
        var atom = Assert.Single(atoms);
        Assert.Equal(DerivedStatChannels.CombatPowerOmni, atom.Channel);
        Assert.Equal(DerivedModifierOp.Flat, atom.Op);
        Assert.Equal(ContributionSourceIds.Aura("Might"), atom.SourceId);
        Assert.Equal(27, atom.Amount); // 5359 * 5 * 1000 / 1_000_000 = 26.795 -> 27
    }

    [Fact]
    public void Two_channel_aura_splits_evenly_and_unknown_aura_is_skipped()
    {
        var state = State(might: 1, onslaught: 5);
        var atoms = AuraContributionReader.BoundAtomsFor(1, state, new[] { "Onslaught", "not-real" }, Rung7To10());
        Assert.Equal(2, atoms.Count);
        Assert.Equal(atoms.Sum(a => a.Amount), 27);
        Assert.All(atoms, a => Assert.Equal("aura:Onslaught", a.SourceId));
    }

    [Fact]
    public void No_active_auras_emits_nothing()
    {
        Assert.Empty(AuraContributionReader.BoundAtomsFor(1, State(1, 1), Array.Empty<string>(), Rung7To10()));
    }
}
