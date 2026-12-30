using FusionRpg.Core.Aura;
using FusionRpg.Core.Characters;
using Xunit;

namespace FusionRpg.Core.Tests.Aura;

/// <summary>Q1/Q2 + AE-2B.4: aura magnitude = absolute attribute score × authored per-score scaling ×
/// rung mapping, through AuraTuning.RungMapping and AuraContentCatalog.RungByLevel. No aptitude
/// share and no P(Theta) multiplier.</summary>
public class AuraMagnitudeTests
{
    static AuraTuning Rung7To10() => new(new Dictionary<int, long>
    {
        [7] = 5359, [8] = 7090, [9] = 9379, [10] = 12407,
    }, MaxActiveAuras: 1);

    [Fact]
    public void Hand_computed_expected_value_from_attribute_score_and_rung()
    {
        // rung 7 k=5359; Might=3; perScoreMilli=1000 -> 5359*3*1000 / 1_000_000 = 16.077 -> 16
        var result = AuraMagnitude.Compute(7, 3, new AuraScaling("Might", 1000), Rung7To10());
        Assert.Equal(16, result);
    }

    [Fact]
    public void Exactly_zero_at_zero_attribute_score()
    {
        Assert.Equal(0, AuraMagnitude.Compute(10, 0, new AuraScaling("Might", 1000), Rung7To10()));
    }

    [Fact]
    public void Higher_attribute_score_and_higher_rung_both_increase_magnitude()
    {
        var scaling = new AuraScaling("Might", 1000);
        var low = AuraMagnitude.Compute(7, 1, scaling, Rung7To10());
        var mid = AuraMagnitude.Compute(7, 5, scaling, Rung7To10());
        var highRung = AuraMagnitude.Compute(10, 5, scaling, Rung7To10());
        Assert.True(mid > low);
        Assert.True(highRung > mid);
        Assert.Equal(5, low);   // 5359 / 1000 = 5.359 -> 5
        Assert.Equal(27, mid);  // 5359*5/1000 = 26.795 -> 27
        Assert.Equal(62, highRung); // 12407*5/1000 = 62.035 -> 62
    }

    [Fact]
    public void Data_only_rebalance_changes_value_with_no_code_change()
    {
        var scaling = new AuraScaling("Might", 1000);
        var original = AuraMagnitude.Compute(7, 5, scaling, Rung7To10());
        var scaled = AuraMagnitude.Compute(7, 5, new AuraScaling("Might", 2000), Rung7To10());
        var retuned = AuraMagnitude.Compute(7, 5, scaling,
            new AuraTuning(new Dictionary<int, long> { [7] = 10718 }, MaxActiveAuras: 1));
        Assert.Equal(original * 2, scaled);
        Assert.Equal(original * 2, retuned);
    }

    [Fact]
    public void For_aura_reads_absolute_attributes_and_authored_rung_by_level()
    {
        var row = AuraContentCatalog.Resolve("Might");
        var state = CharacterAttributeSheetEngine.Create("a", 1,
            new CharacterAttributeRules(1, 1, 1, 12, 3, 20, 2, 20, 11, 220, 250));
        Assert.Equal(5, AuraMagnitude.ComputeForAura(row, level: 1, state, Rung7To10())); // rung 7
        Assert.Equal(7, AuraMagnitude.ComputeForAura(row, level: 6, state, Rung7To10())); // rung 8
        Assert.Equal(12, AuraMagnitude.ComputeForAura(row, level: 20, state, Rung7To10())); // rung 10
    }

    [Fact]
    public void Negative_score_and_bad_scaling_and_unknown_rung_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AuraMagnitude.Compute(7, -1, new AuraScaling("Might", 1000), Rung7To10()));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AuraMagnitude.Compute(7, 1, new AuraScaling("Might", 0), Rung7To10()));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AuraMagnitude.Compute(3, 1, new AuraScaling("Might", 1000), Rung7To10()));
    }

    [Fact]
    public void Rung_by_level_table_is_authored_data()
    {
        Assert.Equal(7, AuraContentCatalog.RungForLevel(1));
        Assert.Equal(8, AuraContentCatalog.RungForLevel(6));
        Assert.Equal(9, AuraContentCatalog.RungForLevel(11));
        Assert.Equal(10, AuraContentCatalog.RungForLevel(20));
    }
}
