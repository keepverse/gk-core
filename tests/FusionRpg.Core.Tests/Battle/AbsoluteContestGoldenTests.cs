using FusionRpg.Core.Battle;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Combat;
using Xunit;

namespace FusionRpg.Core.Tests.Battle;

/// <summary>
/// ADR-0048 golden checkpoints (§7 table): slope 11, parity 220/100 scale.
/// Hit = σ((accuracy − dodge)/100) with accuracy/dodge from BattleRuleset.
/// Values assert the ADR's published percentages rounded to 3 decimal places
/// (the 0.9995 row rounds to 1.000; the canonical source is ADR-0048 §7).
/// </summary>
public class AbsoluteContestGoldenTests
{
    static double Hit(int attackerLevel, int defenderLevel) =>
        CombatProbability.Sigmoid(
            BattleRuleset.BaseAccuracy(attackerLevel) - BattleRuleset.BaseDodge(defenderLevel), 100);

    [Theory]
    [InlineData(0, 0, 0.900)]   // parity ≈ 90.0%
    [InlineData(5, 0, 0.940)]   // +5 high side
    [InlineData(0, 5, 0.839)]   // +5 low side
    [InlineData(10, 0, 0.964)]
    [InlineData(0, 10, 0.750)]
    [InlineData(20, 0, 0.988)]
    [InlineData(0, 20, 0.500)]
    [InlineData(50, 0, 0.9995)]
    [InlineData(0, 50, 0.036)]
    public void Hit_checkpoints_match_adr0048_table(int attacker, int defender, double expected)
    {
        Assert.Equal(expected, Hit(attacker, defender), precision: 3);
    }

    [Fact]
    public void Crit_parity_is_about_7_6_percent()
    {
        var crit = CombatProbability.Sigmoid(
            BattleRuleset.BaseCritRate(7) - BattleRuleset.BaseCritResist(7), 100);
        Assert.Equal(0.076, crit, precision: 3);
    }

    [Fact]
    public void Contest_level_is_rpg_plus_five_per_stage()
    {
        Assert.Equal(1, BattleRuleset.ContestLevel(1, 0));
        Assert.Equal(6, BattleRuleset.ContestLevel(1, 1));      // one stage = +5 gap
        Assert.Equal(300, BattleRuleset.ContestLevel(295, 1));
        Assert.Equal(10, BattleRuleset.ContestLevel(10, -3));  // stage index clamps at 0
        // Single implementation: BattleRuleset delegates to CharacterAttributeContest,
        // including its rpgLevel floor of 1 for mortal/no-level callers.
        Assert.Equal(CharacterAttributeContest.ContestLevel(0, 0), BattleRuleset.ContestLevel(0, 0));
        Assert.Equal(CharacterAttributeContest.ContestLevel(9, 2), BattleRuleset.ContestLevel(9, 2));
        // Adjacent stages at equal RPG level reproduce the ADR +5 checkpoint.
        Assert.Equal(0.940, Hit(BattleRuleset.ContestLevel(10, 1), BattleRuleset.ContestLevel(10, 0)), precision: 3);
    }

    [Fact]
    public void Slope_constants_are_the_owner_locked_values()
    {
        Assert.Equal(220, BattleRuleset.AccuracyParity);
        Assert.Equal(11, BattleRuleset.RateSlope);
        Assert.Equal(250, BattleRuleset.CritResistParity);
    }
}
