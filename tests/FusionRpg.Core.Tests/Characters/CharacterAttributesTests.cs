using System.Text.Json;
using FusionRpg.Core.Characters;
using Xunit;

namespace FusionRpg.Core.Tests.Characters;

public class CharacterAttributesTests
{
    static CharacterAttributeRules RulesFromTuning()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "tuning", "character-attributes.v1.json");
            if (File.Exists(candidate))
                return CharacterAttributeRulesLoader.Parse(File.ReadAllText(candidate));
            dir = dir.Parent;
        }
        throw new InvalidOperationException("character-attributes.v1.json not found");
    }

    [Fact]
    public void Tuning_loads_twelve_absolute_attributes_and_locked_numbers()
    {
        var rules = RulesFromTuning();
        Assert.Equal(12, CharacterAttributeIds.All.Count);
        Assert.Equal(1, rules.BaseScore);
        Assert.Equal(12, rules.CreationPoints);
        Assert.Equal(3, rules.PointsPerLevel);
        Assert.Equal(20, rules.HpBase);
        Assert.Equal(2, rules.HpPerVigor);
        Assert.Equal(11, rules.HitSlope);
        Assert.Equal(220, rules.AccuracyParity);
        Assert.Equal(250, rules.CritResistParity);
        Assert.Equal(20, rules.NewbieLevelCap);
        Assert.True(CharacterAttributeIds.IsKnown("Might"));
        Assert.True(CharacterAttributeIds.IsKnown("Ferocity"));
        Assert.False(CharacterAttributeIds.IsKnown("Strength"));
    }

    [Fact]
    public void Slope11_checkpoint_hit_table_and_crit_parity()
    {
        const int level = 10;
        var contestLevel = CharacterAttributeContest.ContestLevel(level);
        var rules = RulesFromTuning();

        // Baseline-only hit at same contest level: σ(220/100) ≈ 0.900.
        var parity = CharacterAttributeContest.HitChance(
            rules.AccuracyParity + rules.HitSlope * contestLevel,
            rules.HitSlope * contestLevel);
        Assert.InRange(parity, 0.89, 0.91);

        // Checkpoint table (ADR-0048 decision 7): gap +5/10/20/50 high side / low side.
        double High(int gap) => CharacterAttributeContest.HitChance(
            rules.AccuracyParity + rules.HitSlope * (contestLevel + gap),
            rules.HitSlope * contestLevel);
        double Low(int gap) => CharacterAttributeContest.HitChance(
            rules.AccuracyParity + rules.HitSlope * contestLevel,
            rules.HitSlope * (contestLevel + gap));
        Assert.InRange(High(5), 0.935, 0.945);
        Assert.InRange(Low(5), 0.83, 0.848);
        Assert.InRange(High(10), 0.96, 0.968);
        Assert.InRange(Low(10), 0.745, 0.755);
        Assert.InRange(High(20), 0.985, 0.991);
        Assert.InRange(Low(20), 0.495, 0.505);
        Assert.InRange(High(50), 0.9994, 0.9996);
        Assert.InRange(Low(50), 0.03, 0.042);

        // Crit parity (~7.6%): critRate = 11×contestLevel, critResist = 11×contestLevel + 250.
        var critParity = CharacterAttributeContest.CritChance(
            rules.HitSlope * contestLevel,
            rules.HitSlope * contestLevel + rules.CritResistParity);
        Assert.InRange(critParity, 0.072, 0.080);
        Assert.Equal(11, rules.HitSlope);
        Assert.Equal(220, rules.AccuracyParity);
        Assert.Equal(250, rules.CritResistParity);
    }

    [Fact]
    public void Create_defaults_are_twelve_base_ones_unspent_12_hp_22_revision_1()
    {
        var rules = RulesFromTuning();
        var state = CharacterAttributeSheetEngine.Create("hero", 1, rules);
        Assert.Equal(12, state.Scores.Count);
        Assert.All(state.Scores.Values, v => Assert.Equal(1, v));
        Assert.Equal(12, state.UnspentPoints);
        Assert.Equal(22, state.HpMax);
        Assert.Equal(22, state.HpCurrent);
        Assert.Equal(1, state.Revision);
        Assert.Equal(12 + 3 * 2, CharacterAttributeSheetEngine.Create("hero", 3, rules).UnspentPoints);
    }

    [Fact]
    public void Allocate_spends_points_and_raises_vigor_hp()
    {
        var rules = RulesFromTuning();
        var state = CharacterAttributeSheetEngine.Create("hero", 1, rules);

        var might = CharacterAttributeSheetEngine.Allocate(state, "Might", 2, 1, rules);
        Assert.True(might.Accepted);
        Assert.NotNull(might.State);
        Assert.Equal(3, might.State!.Score("Might"));
        Assert.Equal(10, might.State.UnspentPoints);
        Assert.Equal(2, might.State.Revision);
        Assert.Equal(22, might.State.HpMax);

        var vigor = CharacterAttributeSheetEngine.Allocate(might.State, "Vigor", 1, 2, rules);
        Assert.True(vigor.Accepted);
        Assert.Equal(2, vigor.State!.Score("Vigor"));
        Assert.Equal(24, vigor.State.HpMax);
        Assert.Equal(24, vigor.State.HpCurrent);
        Assert.Equal(9, vigor.State.UnspentPoints);
    }

    [Fact]
    public void Allocate_refuses_unknown_non_positive_overspend_and_stale_revision_without_changing_state()
    {
        var rules = RulesFromTuning();
        var state = CharacterAttributeSheetEngine.Create("hero", 1, rules);

        var unknown = CharacterAttributeSheetEngine.Allocate(state, "Strength", 1, 1, rules);
        Assert.False(unknown.Accepted);
        Assert.Equal("unknown_attribute", unknown.Code);

        var zero = CharacterAttributeSheetEngine.Allocate(state, "Might", 0, 1, rules);
        Assert.False(zero.Accepted);
        Assert.Equal("invalid_points", zero.Code);

        var negative = CharacterAttributeSheetEngine.Allocate(state, "Might", -2, 1, rules);
        Assert.False(negative.Accepted);
        Assert.Equal("invalid_points", negative.Code);

        var over = CharacterAttributeSheetEngine.Allocate(state, "Might", 13, 1, rules);
        Assert.False(over.Accepted);
        Assert.Equal("insufficient_points", over.Code);

        var stale = CharacterAttributeSheetEngine.Allocate(state, "Might", 1, 99, rules);
        Assert.False(stale.Accepted);
        Assert.Equal("stale_revision", stale.Code);

        Assert.Equal(1, state.Score("Might"));
        Assert.Equal(12, state.UnspentPoints);
        Assert.Equal(1, state.Revision);
    }
}
