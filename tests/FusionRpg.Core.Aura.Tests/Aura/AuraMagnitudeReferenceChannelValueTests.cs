using FusionRpg.Core.Aura;
using Xunit;

namespace FusionRpg.Core.Tests.Aura;

/// <summary>Q1/Q2 + AE-2B.4: even channel split conserves the absolute-score magnitude total, with no
/// share/P(Theta) term.</summary>
public class AuraMagnitudeReferenceChannelValueTests
{
    static AuraTuning Rung7To10() => new(new Dictionary<int, long>
    {
        [7] = 5359, [8] = 7090, [9] = 9379, [10] = 12407,
    }, MaxActiveAuras: 1);

    static AuraScaling Scaling() => new("Onslaught", 1000);

    [Fact]
    public void A_single_channel_aura_gets_the_whole_total()
    {
        var total = AuraMagnitude.Compute(7, 3, Scaling(), Rung7To10());
        var value = AuraMagnitude.ChannelValue(0, 1, 7, 3, Scaling(), Rung7To10());
        Assert.Equal(total, value);
    }

    [Fact]
    public void Two_channels_split_evenly_and_conserve_the_total()
    {
        var total = AuraMagnitude.Compute(7, 3, Scaling(), Rung7To10()); // 16
        var a = AuraMagnitude.ChannelValue(0, 2, 7, 3, Scaling(), Rung7To10());
        var b = AuraMagnitude.ChannelValue(1, 2, 7, 3, Scaling(), Rung7To10());
        Assert.Equal(total, a + b);
        Assert.True(Math.Abs(a - b) <= 1);
    }

    [Fact]
    public void Uses_the_floor_rung_not_the_ceiling()
    {
        var atMin = AuraMagnitude.Compute(AuraTuning.MinRung, 3, Scaling(), Rung7To10());
        var atMax = AuraMagnitude.Compute(AuraTuning.MaxRung, 3, Scaling(), Rung7To10());
        Assert.NotEqual(atMin, atMax);
        Assert.Equal(atMin, AuraMagnitude.ChannelValue(0, 1, AuraTuning.MinRung, 3, Scaling(), Rung7To10()));
    }

    [Fact]
    public void Changing_rung_tuning_changes_the_value_directly()
    {
        var baseline = AuraMagnitude.ChannelValue(0, 1, 7, 3, Scaling(), Rung7To10());
        var doubled = new AuraTuning(new Dictionary<int, long> { [7] = 10718 }, MaxActiveAuras: 1);
        Assert.Equal(baseline * 2, AuraMagnitude.ChannelValue(0, 1, 7, 3, Scaling(), doubled));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Refuses_non_positive_channel_count(int count)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AuraMagnitude.ChannelValue(0, count, 7, 3, Scaling(), Rung7To10()));
    }

    [Fact]
    public void Refuses_out_of_range_channel_index()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            AuraMagnitude.ChannelValue(2, 2, 7, 3, Scaling(), Rung7To10()));
    }
}
