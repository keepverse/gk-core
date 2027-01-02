using Xunit;

namespace Keepverse.Rpg.Tests;

public sealed class GroundTests
{
    [Theory]
    [InlineData("fire", "grass", "Coal")]
    [InlineData("fire", "frost", "Lake")]
    [InlineData("frost", "lake", "Frost")]
    [InlineData("frost", "coal", "Bare")]
    public void An_element_changes_the_ground_it_hits(string skill, string before, string after) =>
        Assert.Equal(after, new Scene().Foe("post", 2, 0).Ground(before, (2, 0)).Use(skill, 2, 0).GroundAt(2, 0));

    [Fact]
    public void Storm_runs_through_connected_water_at_half_and_reaches_everyone_in_it()
    {
        var s = new Scene().At(-1, 0).Troops(1, 0).Foe("post", 0, 0).Foe("post", 2, 0).Foe("post", 4, 0)
            .Ground("lake", (-1, 0), (0, 0), (1, 0), (2, 0)).Use("storm", 0, 0);
        Assert.Equal((90, 95, 100), (s[1].Hp, s[2].Hp, s[3].Hp));
        Assert.Equal((300 - 5, 100 - 5), (s.Troop.Hp, s.Hero.Hp));
    }

    [Fact]
    public void Ember_spreads_to_brush_and_goes_out_after_three_round_ends()
    {
        var s = new Scene().At(-4, 0).Foe("post", 4, 0).Ground("coal", (0, 0)).Ground("grass", (1, 0), (2, 0)).Start();
        s.End();
        Assert.Equal(("Coal", "Coal", "Grass"), (s.GroundAt(0, 0), s.GroundAt(1, 0), s.GroundAt(2, 0)));
        s.End().End();
        Assert.Equal(("Bare", "Bare", "Coal"), (s.GroundAt(0, 0), s.GroundAt(1, 0), s.GroundAt(2, 0)));
    }

    [Fact]
    public void Water_costs_two_and_puts_out_fire()
    {
        var s = new Scene().At(0, 0).Foe("post", 4, 0).Ground("coal", (-1, 0)).Ground("lake", (-2, 0), (-3, 0)).Start();
        Assert.DoesNotContain(new Hex(-3, 0), Battle.Moves(s.State));
        s.Move(-1, 0).End();
        Assert.Equal(1 + 1, s.Stacks(s.Hero, "burn"));
        s.Move(-2, 0);
        Assert.Equal(0, s.Stacks(s.Hero, "burn"));
    }

    [Fact]
    public void A_walk_goes_around_fire_when_it_can()
    {
        var s = new Scene().Foe("post", 4, 0).Ground("coal", (-1, 0)).Move(-2, 0);
        Assert.Equal(0, s.Stacks(s.Hero, "burn"));
        Assert.Equal(3, s.Events.OfType<Moved>().Single().Path.Count);
    }

    [Fact]
    public void Stone_and_brush_block_sight_and_one_clear_side_is_enough()
    {
        bool Sees(Scene s, int q, int r) => Battle.Targets(s.Start().State, "skill.fire").Contains(new Hex(q, r));
        Assert.False(Sees(new Scene().Foe("post", 3, 0).Ground("rock", (1, 0)), 3, 0));
        Assert.False(Sees(new Scene().Foe("post", 3, 0).Ground("grass", (1, 0)), 3, 0));
        Assert.True(Sees(new Scene().Foe("post", 3, 0).Ground("grass", (3, 0), (0, 0)), 3, 0));
        Assert.True(Sees(new Scene().Foe("post", 1, 1).Ground("rock", (1, 0)), 1, 1));
        Assert.True(Sees(new Scene().Foe("post", 1, 1).Ground("rock", (0, 1)), 1, 1));
        Assert.False(Sees(new Scene().Foe("post", 1, 1).Ground("rock", (1, 0), (0, 1)), 1, 1));
    }

    [Fact]
    public void Brush_softens_ranged_hits_from_two_hexes()
    {
        Assert.Equal(95, new Scene().Foe("post", 2, 0).Ground("grass", (2, 0)).Use("line", 2, 0)[1].Hp);
        Assert.Equal(90, new Scene().Foe("post", 1, 0).Ground("grass", (1, 0)).Use("line", 1, 0)[1].Hp);
    }

    [Fact]
    public void A_ground_may_expose_as_well_as_cover_and_the_hit_says_so()
    {
        var hit = new Scene().Foe("post", 2, 0).Ground("glare", (2, 0)).Use("line", 2, 0).Events.OfType<Hit>().First();
        Assert.Equal((15, "ground.glare"), (hit.Amount, hit.Boosts.Single()));
        Assert.Empty(new Scene().Foe("post", 1, 0).Ground("glare", (1, 0)).Use("line", 1, 0).Events.OfType<Hit>().First().Boosts);
    }

    [Fact]
    public void A_closing_ring_burns_for_good_and_stays_burning()
    {
        var s = new Scene().At(0, 0).Foe("post", 2, 0).Twist("ring").Start().End().End();
        Assert.Equal(("Coal", "Bare"), (s.GroundAt(4, 0), s.GroundAt(3, 0)));
        s.End().End().End();
        Assert.Equal(("Coal", "Coal"), (s.GroundAt(4, 0), s.GroundAt(3, 0)));
    }
}
