using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>The player's own may fight by themselves, one turn or all of them.</summary>
public sealed class AutoTests
{
    /// <summary>With the same rules, no luck and no patience: it ends, it ends the same way, and a fair fight is not thrown away.</summary>
    [Fact]
    public void Who_is_left_to_themselves_fights_a_whole_battle()
    {
        var (fights, won) = (0, 0);
        foreach (var seed in Enumerable.Range(1, 8))
        {
            var run = GrownHero.Of("Captain", 5).Run((ulong)seed * 7919);
            var offer = run.Offers[1];
            BattleState Fight()
            {
                var step = Battle.Start(Pack.Rules, run.Meet(Pack.Rules, offer.Fight));
                for (var turns = 0; step.State.Outcome == Outcome.None; turns++)
                {
                    Assert.True(turns < 400, "nobody gets anywhere");
                    step = Battle.Apply(step.State, BattleCommand.Auto);
                    Assert.Null(step.Refusal);
                }
                return step.State;
            }
            var (once, again) = (Fight(), Fight());
            Assert.Equal(once.Fighters.Select(f => (f.Name, f.Hp)), again.Fighters.Select(f => (f.Name, f.Hp)));
            fights++;
            if (once.Outcome == Outcome.Won) won++;
        }
        Assert.InRange(won, fights / 2, fights);
    }
}
