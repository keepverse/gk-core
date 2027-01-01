using Xunit;

namespace Keepverse.Rpg.Tests;

public sealed class PushTests
{
    [Fact]
    public void A_free_push_moves_the_whole_way_and_hurts_nobody()
    {
        var s = new Scene().At(-2, 0).Foe("post", -1, 0).Use("shove", -1, 0);
        Assert.Equal(new Hex(2, 0), s[1].Hex);
        Assert.Equal(90, s[1].Hp);
    }

    [Fact]
    public void An_impact_hurts_by_the_steps_left_ignores_armour_and_staggers_only_the_pushed_one()
    {
        // Push 3, one free hex: two steps left, 0.5 x 10 x 2 = 10 to both, after a hit of 10 - 8 armour, at least a quarter.
        var s = new Scene().Foe("tank", 1, 0).Foe("tank", 3, 0).Use("shove", 1, 0);
        Assert.Equal(new Hex(2, 0), s[1].Hex);
        Assert.Equal(100 - 3 - 10, s[1].Hp);
        Assert.Equal(100 - 10, s[2].Hp);
        Assert.Equal((1, 0), (s.Stacks(s[1], "stun"), s.Stacks(s[2], "stun")));
        Assert.Equal(0, s[1].Stats.Armour);
    }

    [Fact]
    public void Stone_breaks_and_the_rim_does_not()
    {
        var stone = new Scene().Foe("post", 1, 0).Ground("rock", (2, 0)).Use("shove", 1, 0);
        Assert.Equal((new Hex(1, 0), 100 - 10 - 15, "Bare"), (stone[1].Hex, stone[1].Hp, stone.GroundAt(2, 0)));
        var rim = new Scene().At(3, 0).Foe("post", 4, 0).Use("shove", 4, 0);
        Assert.Equal((new Hex(4, 0), 100 - 10 - 15), (rim[1].Hex, rim[1].Hp));
        Assert.Equal(new Hex(5, 0), rim.Events.OfType<Impact>().Single().Into);
    }

    [Fact]
    public void Impact_spares_no_friend()
    {
        var s = new Scene().Troops(2, 0).Foe("post", 1, 0).Use("shove", 1, 0);
        Assert.Equal(300 - 15, s.Troop.Hp);
    }

    [Fact]
    public void Ice_lengthens_a_push_and_ground_works_on_the_way()
    {
        var s = new Scene().At(-4, 0).Foe("post", -3, 0).Ground("frost", (-2, 0), (-1, 0)).Ground("coal", (0, 0)).Use("shove", -3, 0);
        Assert.Equal(new Hex(2, 0), s[1].Hex);
        Assert.Equal(1, s.Stacks(s[1], "burn"));
    }

    [Fact]
    public void Weight_shortens_a_push_and_the_rooted_stay()
    {
        Assert.Equal(new Hex(1, 0), new Scene().At(-2, 0).Foe("heavy", -1, 0).Use("shove", -1, 0)[1].Hex);
        var rooted = new Scene().Foe("root", 1, 0).Foe("post", 2, 0).Use("shove", 1, 0);
        Assert.Equal((new Hex(1, 0), 90, 0), (rooted[1].Hex, rooted[1].Hp, rooted.Stacks(rooted[1], "stun")));
    }

    [Fact]
    public void A_pull_stops_beside_the_puller_and_bleeds_every_hex()
    {
        // Hit 10, then two hexes of bleeding at 0.2 x 10 each.
        var s = new Scene().At(-3, 0).Foe("post", 1, 0).Use("hook", 1, 0);
        Assert.Equal((new Hex(-1, 0), 100 - 10 - 4), (s[1].Hex, s[1].Hp));
        var near = new Scene().At(-3, 0).Foe("post", -1, 0).Use("hook", -1, 0);
        Assert.Equal((new Hex(-2, 0), 100 - 10 - 2), (near[1].Hex, near[1].Hp));
        Assert.Empty(near.Events.OfType<Impact>());
    }
}
