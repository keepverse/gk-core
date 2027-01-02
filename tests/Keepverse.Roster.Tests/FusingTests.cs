using Keepverse.Roster;
using Xunit;

namespace Keepverse.Roster.Tests;

public class FusingTests
{
    static readonly Dictionary<Rung, int> Nothing = new();
    static readonly FusionRules R = new(Nothing, 15, new Dictionary<Rung, IReadOnlyDictionary<string, int>>(), new Dictionary<string, IReadOnlyDictionary<string, int>>(), Nothing);

    /// <summary>Each star takes one person more than the last, and every one given is worth the same.</summary>
    [Fact]
    public void A_star_is_worth_what_it_took()
    {
        Assert.Equal(new[] { 2, 3, 4, 5, 6 }, Enumerable.Range(0, 5).Select(Fusing.Takes));
        for (var stars = 1; stars <= 10; stars++)
        {
            Assert.Equal(Enumerable.Range(0, stars).Sum(Fusing.Takes), Fusing.Given(stars));
            Assert.InRange(Fusing.Strength(R, stars) - 0.75m * Fusing.Given(stars), -0.05m, 0.05m);
        }
        Assert.Equal((0m, 15m), (Fusing.Strength(R, 0), Fusing.Strength(R, 5)));
    }
}
