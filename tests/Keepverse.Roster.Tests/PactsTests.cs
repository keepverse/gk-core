using Keepverse.Roster;
using Xunit;

namespace Keepverse.Roster.Tests;

public class PactsTests
{
    static readonly PactRules R = new(1000, 300, 200, 15, 10, 100, 25, 6, 300, new PactRank[] { new("bound", "-", 200), new("sworn", "-", 400), new("trusted", "-", 600), new("devoted", "-", 800) }, Array.Empty<Temper>());
    static Temper T(int gain = 100, int decay = 100) => new("t", "-", "-", gain, decay, 100);

    [Theory]
    [InlineData(199, null, true)]
    [InlineData(200, "bound", false)]
    [InlineData(399, "bound", false)]
    [InlineData(400, "sworn", false)]
    [InlineData(1000, "devoted", false)]
    public void Ranks_begin_where_they_say(int loyalty, string? rank, bool refuses) => Assert.Equal((rank, refuses), (Pacts.RankOf(R, new(loyalty, true))?.Id, Pacts.Refuses(R, new(loyalty, true))));

    [Fact]
    public void Loyalty_moves_by_what_was_done_and_by_temper()
    {
        Assert.Equal(new[] { 315, 318, 290 }, new[] { Pacts.Fought(R, new(300, true), T(), true), Pacts.Fought(R, new(300, true), T(gain: 120), true), Pacts.Fought(R, new(300, true), T(gain: 120), false) }.Select(p => p.Loyalty));
        Assert.Equal((R.Begins, 950), (Pacts.Honoured(R, new(R.Begins - 10, true), T()).Loyalty, Pacts.Honoured(R, new(950, true), T()).Loyalty));
        // Hunger takes what was earned and no more; only defeat makes anyone refuse.
        Assert.Equal(new[] { 275, 200, 150 }, new[] { 300, 210, 150 }.Select(l => Pacts.Starved(R, new(l, true), T()).Loyalty));
        Assert.Equal(new[] { 300, 600, 900 }, Enumerable.Range(0, 3).Select(n => Pacts.PriceOfPlace(R, n)));
    }
}
