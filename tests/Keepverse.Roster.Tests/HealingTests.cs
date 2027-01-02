using Keepverse.Roster;
using Xunit;

namespace Keepverse.Roster.Tests;

public class HealingTests
{
    static readonly WoundRules R = new(new WoundTier[] { new("light", "-", "-", 15, 1), new("grave", "-", "-", 30, 2), new("mortal", "-", "-", 50, 3) }, 35, 2, 3);

    static (int Tier, bool Dies) After(params Through[] how)
    {
        (Wound? now, var dies) = (null, false);
        foreach (var h in how) if (!dies) (now, dies) = Healing.After(R, now, h);
        return (now?.Tier ?? 0, dies);
    }

    [Theory]
    [InlineData(new[] { Through.Fell }, 2, false)]
    [InlineData(new[] { Through.Fell, Through.Fell }, 3, false)]
    [InlineData(new[] { Through.Fell, Through.Fell, Through.Fell }, 0, true)]
    [InlineData(new[] { Through.Hurt, Through.Fell }, 3, false)]
    [InlineData(new[] { Through.Hurt, Through.Hurt, Through.Hurt, Through.Hurt }, 3, false)]
    [InlineData(new[] { Through.Hurt, Through.Hurt, Through.Hurt, Through.Whole, Through.Hurt, Through.Whole }, 3, false)]
    [InlineData(new[] { Through.Hurt, Through.Hurt, Through.Hurt, Through.Whole, Through.Hurt, Through.Whole, Through.Whole }, 0, true)]
    [InlineData(new[] { Through.Whole, Through.Rested }, 0, false)]
    // Left alone on the march it gets worse, and in the end it kills.
    [InlineData(new[] { Through.Fell, Through.Whole, Through.Whole }, 2, false)]
    [InlineData(new[] { Through.Fell, Through.Whole, Through.Whole, Through.Whole }, 3, false)]
    [InlineData(new[] { Through.Fell, Through.Whole, Through.Whole, Through.Whole, Through.Whole, Through.Whole, Through.Whole }, 0, true)]
    // In camp it heals step by step, and a march in between begins the count anew.
    [InlineData(new[] { Through.Fell, Through.Rested }, 2, false)]
    [InlineData(new[] { Through.Fell, Through.Rested, Through.Rested }, 1, false)]
    [InlineData(new[] { Through.Fell, Through.Rested, Through.Rested, Through.Rested }, 0, false)]
    [InlineData(new[] { Through.Fell, Through.Rested, Through.Whole, Through.Rested }, 2, false)]
    public void A_wound_goes_step_by_step(Through[] how, int tier, bool dies) => Assert.Equal((tier, dies), After(how));

    [Fact]
    public void What_is_told_beforehand_is_what_happens()
    {
        foreach (var was in Enumerable.Range(1, 3).SelectMany(t => Enumerable.Range(0, 3).SelectMany(s => new[] { new Wound(t, s), new Wound(t, s) { Marching = true } })))
        {
            if (!was.Marching && was.Since >= R.Tiers[was.Tier - 1].Rests) continue;
            Assert.Equal(Healing.Deadly(R, was), Healing.After(R, was, Through.Fell).Dies);
            var (now, rests) = ((Wound?)was, 0);
            while (now is not null) (now, rests) = (Healing.After(R, now, Through.Rested).Now, rests + 1);
            Assert.Equal(Healing.Until(R, was), rests);
            (now, var marches) = (was, 0);
            while (now is { } n && n.Tier == was.Tier) (now, marches) = (Healing.After(R, n, Through.Whole).Now, marches + 1);
            Assert.Equal(Healing.Left(R, was), marches);
        }
    }
}
