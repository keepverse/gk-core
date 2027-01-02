using Keepverse.Kernel;
using Xunit;

namespace Keepverse.Roster.Tests;

/// <summary>The altar keeps its word: what it shows is what it gives, and nobody waits past a sure call.</summary>
public class CallingTests
{
    static readonly CallingRates Rates = new(new Dictionary<Rung, int>
    {
        [Rung.Almanac] = 2, [Rung.Sunwoven] = 8, [Rung.Firstseed] = 15, [Rung.Heirloom] = 25, [Rung.Chimeric] = 40, [Rung.Fused] = 60, [Rung.Cultivated] = 100, [Rung.Grafted] = 150, [Rung.Sprout] = 250,
    }, SureHeirloom: 25, SureSunwoven: 55, RampFrom: 41, Ramp: 60, FloorOfTen: Rung.Cultivated);

    static readonly Rung[] Standing = { Rung.Chaff, Rung.Cultivated, Rung.Heirloom, Rung.Sunwoven };

    [Fact]
    public void A_hundred_thousand_calls_match_what_is_shown_and_nobody_passes_a_sure_call()
    {
        var draw = RandomStream.Of(7, "calls");
        var (waited, came) = (Waited.None, new Dictionary<Rung, int>());
        const int Calls = 100_000;
        for (var i = 0; i < Calls; i++)
        {
            (var one, waited) = Calling.Roll(Rates, 1, waited, Standing.Contains, draw);
            came[one[0]] = came.GetValueOrDefault(one[0]) + 1;
            Assert.True(waited.SinceHeirloom < Rates.SureHeirloom && waited.SinceSunwoven < Rates.SureSunwoven);
        }
        Assert.Equal(Standing, came.Keys.Order());
        // What the page shows is what a long row of calls gives, the sure calls counted in.
        var shown = Calling.InTheLongRun(Rates, Standing.Contains);
        Assert.InRange(shown.Values.Sum(), 999.5m, 1000.5m);
        foreach (var (rung, perMille) in shown) Assert.InRange(came[rung] * 1000m / Calls, perMille - 5, perMille + 5);
    }

    [Fact]
    public void Ten_at_once_hold_one_of_the_floor_or_better()
    {
        var draw = RandomStream.Of(3, "tens");
        for (var i = 0; i < 2000; i++) Assert.Contains(Calling.Roll(Rates, 10, Waited.None, Standing.Contains, draw).Came, r => r >= Rung.Cultivated);
    }

    [Fact]
    public void The_same_seed_gives_the_same_people()
    {
        IReadOnlyList<Rung> Of(ulong seed) => Calling.Roll(Rates, 50, new(20, 30), Standing.Contains, RandomStream.Of(seed, "x")).Came;
        Assert.Equal(Of(1), Of(1));
        Assert.NotEqual(Of(1), Of(2));
    }
}
