using Xunit;

namespace Keepverse.Rpg.Tests;

public sealed class TriggerTests
{
    static Scene Hero(string nodes, string weapon = "club") => new(Small.Hero(nodes, weapon));

    [Fact]
    public void Impact_strikes_at_any_distance_without_a_second_push()
    {
        // Hit 10, one step, two left: 10 each way, then a Strike at half with no armour to stop it.
        var s = Hero("ram push").Foe("tank", 1, 0).Ground("rock", (3, 0)).Use("shove", 1, 0);
        Assert.Equal((new Hex(2, 0), 100 - 3 - 15 - 5), (s[1].Hex, s[1].Hp));
    }

    [Fact]
    public void Pushing_gives_ward() => Assert.Equal(10, Hero("bulwark").Foe("post", 1, 0).Use("shove", 1, 0).Hero.Ward);

    /// <summary>Five bodies strike as three, but only two of them get at someone who stands in a narrow place; and who sweeps
    /// strikes three of five at once, and never more than there are.</summary>
    [Theory]
    [InlineData("gated", 5, 70, 490)]
    [InlineData("narrow", 5, 85, 490)]
    [InlineData("sweep", 5, 70, 470)]
    [InlineData("sweep", 2, 85, 180)]
    public void Only_so_many_get_at_one_and_a_large_one_strikes_several(string node, int bodies, int hero, int foe)
    {
        var s = Hero(node).Foe("walker", 1, 0, bodies).Use("hit", 1, 0);
        Assert.Equal(foe, s[1].Hp);
        Assert.Equal(hero, s.End().Hero.Hp);
    }

    /// <summary>Whoever is thrown may die on the way, and whoever threw may have fallen: the wall is still there.</summary>
    [Fact]
    public void A_throw_lands_even_when_nobody_is_left_of_either()
    {
        var s = Hero("mains").Foe("post", 1, 0).Start();
        for (var hits = 1; s[1].Alive; hits++)
        {
            s.Use("hit", 1, 0);
            if (s[1].Alive && hits % 2 == 0) s.End();
        }
        Assert.Equal((0, 1, 1m), (s[1].Bodies, s.Hero.Reaching(s[1]), s.Hero.Blows(s[1])));
        Assert.Equal(1m, s[1].Blows(s.Hero));
    }

    [Fact]
    public void Nobody_answers_an_answer()
    {
        var s = Hero("answer").Foe("thorn", 1, 0).Use("hit", 1, 0);
        Assert.Equal((95, 90), (s.Hero.Hp, s[1].Hp));
    }

    [Fact]
    public void Answering_happens_once_a_round_and_thorns_every_time()
    {
        var s = Hero("answer").Foe("post", 1, 0).Foe("post", 0, 1).End();
        Assert.Equal((95, 100), (s[1].Hp, s[2].Hp));
        var thorn = Hero("mains").Foe("thorn", 1, 0).Use("hit", 1, 0).Use("hit", 1, 0);
        Assert.Equal(90, thorn.Hero.Hp);
    }

    [Fact]
    public void Leeching_heals_by_damage_dealt_on_every_hit()
    {
        var s = Hero("leech").Foe("post", 1, 0).Foe("post", 0, 1).End();
        Assert.Equal(80, s.Hero.Hp);
        Assert.Equal(90, s.Use("arc", 1, 0).Hero.Hp);
    }

    [Fact]
    public void Troops_join_a_main_when_the_target_is_in_their_reach()
    {
        // Both stand in a pincer: 15, and 15 from three bodies at half.
        Assert.Equal(100 - 15 - 15, Hero("will").Troops(2, 0).Foe("post", 1, 0).Use("hit", 1, 0)[1].Hp);
        Assert.Equal(90, Hero("will").Troops(4, 0).Foe("post", 1, 0).Use("hit", 1, 0)[1].Hp);
    }

    [Fact]
    public void An_order_strikes_now_marches_first_and_can_be_your_own()
    {
        Assert.Equal(90, new Scene().Troops(2, 0).Foe("post", 3, 0).Use("order", 3, 0)[1].Hp);
        var march = Hero("march").Troops(0, 1).Foe("post", 3, 0).Use("order", 3, 0);
        Assert.Equal((90, 1), (march[1].Hp, march.Troop.Hex.DistanceTo(new(3, 0))));
        Assert.Equal(95, Hero("self").Foe("post", 1, 0).Use("order", 1, 0)[1].Hp);
        Assert.NotNull(Battle.Refuse(new Scene().Foe("post", 1, 0).Start().State, BattleCommand.Use("skill.order", new(1, 0))));
    }

    [Fact]
    public void A_ranged_kill_gives_the_main_back_once_a_round()
    {
        var always = string.Join(" ", Enumerable.Repeat("brawn", 18)); // enough to fell a body with each shot
        var s = Hero("season " + always, "bow").Foe("post", 2, 0).Foe("post", 3, -1).Foe("post", 4, 0).Use("hit", 2, 0);
        Assert.False(s[1].Alive);
        s.Use("hit", 3, -1);
        Assert.Equal("No Main action left.", Battle.Blocked(s.State, s.Hero, "skill.hit"));
    }

    [Fact]
    public void Far_strikes_charge_and_near_ones_do_not()
    {
        Assert.Equal(1, Hero("far", "bow").Foe("post", 3, 0).Use("hit", 3, 0) is var s ? s.Stacks(s[1], "spark") : -1);
        Assert.Equal(0, Hero("far", "bow").Foe("post", 2, 0).Use("hit", 2, 0) is var n ? n.Stacks(n[1], "spark") : -1);
    }

    [Fact]
    public void A_flashpoint_lands_every_tick_left_and_half_beside()
    {
        // Burning holds two ticks of 5.
        var s = Hero("flash mains").Foe("post", 2, 0).Foe("post", 3, 0).Use("fire", 2, 0).Use("line", 2, 0);
        Assert.Equal((100 - 10 - 10 - 10, 0, 95), (s[1].Hp, s.Stacks(s[1], "burn"), s[2].Hp));
    }

    [Fact]
    public void Felling_a_burning_body_spreads_the_fire()
    {
        var s = Hero("spread mains more more more more more more").Foe("post", 1, 0).Foe("post", 2, 0).Use("fire", 1, 0).Use("shove", 1, 0);
        Assert.False(s[1].Alive);
        Assert.Equal((1, "Coal"), (s.Stacks(s[2], "burn"), s.GroundAt(1, 0)));
    }

    [Fact]
    public void Burning_can_be_turned_into_healing_and_a_trail()
    {
        var s = Hero("taken trail").Foe("post", 1, 0).End().Move(0, 1);
        Assert.Equal("Coal", s.GroundAt(0, 0));
        Assert.Equal(90, s.Hero.Hp);
        s.End();
        var hp = s.Hero.Hp;
        s.Move(0, 0);
        Assert.Equal(1, s.Stacks(s.Hero, "burn"));
        s.End();
        Assert.Equal(hp - 10 + 10, s.Hero.Hp);
    }

    [Fact]
    public void Ending_on_water_wards_and_healing_spills_to_the_troops()
    {
        var s = Hero("shore spill").At(-2, 0).Troops(-3, 0).Foe("post", 4, 0).Ground("lake", (-2, 0)).End();
        Assert.Equal((10, 5), (s.Hero.Ward, s.Troop.Ward));
    }

    [Fact]
    public void A_mark_lands_where_it_was_put()
    {
        var s = new Scene().At(-2, 0).Foe("seer", 4, 0).End();
        var mark = Assert.Single(BattlePages.View(s.State, Scene.Any).Marks);
        Assert.Equal(("foe-1", "skill.mark"), (mark.Actor, mark.Skill));
        Assert.Contains(new Hex(-2, 0), mark.Hexes);
        // The mark's 10, then the burn it left ticks for 5.
        Assert.Equal(85, new Scene().At(-2, 0).Foe("seer", 4, 0).End().End().Hero.Hp);
        Assert.Equal(100, s.Move(-4, 0).End().Hero.Hp);
    }
}
