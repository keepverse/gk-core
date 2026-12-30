using FusionRpg.Core.Battle;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Combat;
using FusionRpg.Core.Stats.Derived;
using Xunit;

namespace FusionRpg.Core.Tests.Characters;

public class AbsoluteAttributesBattleTests
{
    static CharacterAttributeRules Rules() =>
        new(1, 1, 1, 12, 3, 20, 2, 20, 11, 220, 250);

    static CharacterAttributeState State(int level = 4) => new()
    {
        InstanceId = "hero",
        Scores = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Might"] = 5, ["Fortitude"] = 3, ["Vigor"] = 2, ["Onslaught"] = 1,
            ["Agility"] = 1, ["Composure"] = 2, ["Pierce"] = 1, ["Focus"] = 1,
            ["Bulwark"] = 1, ["Retribution"] = 1, ["Precision"] = 4, ["Ferocity"] = 3,
        },
        UnspentPoints = 0,
        HpCurrent = 24,
        HpMax = 24,
        Revision = 1,
    };

    [Fact]
    public void BattleHubCompose_reads_absolute_attributes_and_slope11_contest()
    {
        var rules = Rules();
        var state = State();
        var setup = new BattleActorSetup
        {
            Key = "squad:0",
            Side = "squad",
            SpeciesId = "hero",
            TypeId = 1,
            Level = 4,
            MaxHp = rules.MaxHp(state.Score("Vigor")),
            Atk = state.Score("Might"),
            Defense = state.Score("Fortitude"),
            HubInputs = new BattleHubInputs
            {
                CharacterAttributes = state,
                CharacterRules = rules,
            }
        };

        var snap = BattleHubCompose.Resolve(setup).Derived;
        var contestLevel = CharacterAttributeContest.ContestLevel(4);

        Assert.Equal(5, snap.Get(DerivedStatChannels.CombatPowerOmni, 0));
        Assert.Equal(3, snap.Get(DerivedStatChannels.CombatDefenseOmni, 0));
        Assert.Equal(CharacterAttributeContest.Accuracy(rules, contestLevel, state.Score("Precision")),
            snap.Get(DerivedStatChannels.CombatAccuracyOmni, 0));
        Assert.Equal(CharacterAttributeContest.Dodge(rules, contestLevel, state.Score("Agility")),
            snap.Get(DerivedStatChannels.CombatDodgeOmni, 0));
        Assert.Equal(CharacterAttributeContest.CritRate(rules, contestLevel, state.Score("Ferocity")),
            snap.Get(DerivedStatChannels.CombatCritRateOmni, 0));
        Assert.Equal(CharacterAttributeContest.CritResist(rules, contestLevel, state.Score("Composure")),
            snap.Get(DerivedStatChannels.CombatCritResistOmni, 0));
        Assert.Equal(24, snap.Get(DerivedStatChannels.ResourceMax("hp"), 0));
    }

    [Fact]
    public void Without_absolute_attributes_BattleHubCompose_keeps_the_theta_baseline()
    {
        var setup = new BattleActorSetup
        {
            Key = "wave:0",
            Side = "wave",
            SpeciesId = "wave",
            TypeId = 1,
            Level = 4,
            MaxHp = 100,
            Atk = 10,
            Defense = 3,
        };
        var snap = BattleHubCompose.Resolve(setup).Derived;
        Assert.Equal(BattleRuleset.BaseAccuracy(4), snap.Get(DerivedStatChannels.CombatAccuracyOmni, 0));
        Assert.Equal(BattleRuleset.BaseDodge(4), snap.Get(DerivedStatChannels.CombatDodgeOmni, 0));
        Assert.Equal(BattleRuleset.BaseCritRate(4), snap.Get(DerivedStatChannels.CombatCritRateOmni, 0));
        Assert.Equal(BattleRuleset.BaseCritResist(4), snap.Get(DerivedStatChannels.CombatCritResistOmni, 0));
    }

    [Fact]
    public void BattleEngine_resolves_a_battle_with_absolute_attribute_actors()
    {
        var rules = Rules();
        BattleActorSetup Actor(string key, string side) => new()
        {
            Key = key,
            Side = side,
            SpeciesId = "hero",
            TypeId = 1,
            Level = 4,
            MaxHp = rules.MaxHp(2),
            Atk = 5,
            Defense = 3,
            HubInputs = new BattleHubInputs
            {
                CharacterAttributes = State(),
                CharacterRules = rules,
            }
        };
        var setup = new BattleSetup
        {
            WaveId = "absolute-smoke",
            Squad = new[] { Actor("squad:0", "squad") },
            Wave = new[] { Actor("wave:0", "wave") },
        };
        var report = BattleEngine.Resolve(setup, seed: 7);
        Assert.True(report.Outcome is BattleOutcome.Victory or BattleOutcome.Defeat or BattleOutcome.Stalemate);
        Assert.NotEmpty(report.Events);
    }
}
