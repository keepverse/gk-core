using Xunit;

namespace Keepverse.Rpg.Tests;

public sealed class StatusTests
{
    [Fact]
    public void Who_is_thrown_into_a_hole_loses_the_very_next_turn_and_then_climbs_out()
    {
        var s = new Scene().At(0, 0).Foe("boar", 1, 0).Use("shove", 1, 0);
        // Wherever a boar ends that is thrown so, there is the hole.
        var there = s[1].Hex;
        s = new Scene().At(0, 0).Ground("hole", (there.Q, there.R)).Foe("boar", 1, 0).Use("shove", 1, 0);
        Assert.Equal((there, 1), (s[1].Hex, s.Stacks(s[1], "stuck")));
        var before = s.Hero.Hp;
        s.End();
        Assert.Equal((there, before, 0), (s[1].Hex, s.Hero.Hp, s.State.Marks.Count));
        // It still stands in the hole, and is not caught a second time.
        s.End();
        Assert.True(s[1].Hex != there || s.Hero.Hp < before || s.State.Marks.Count > 0);
    }

    [Fact]
    public void Burning_ticks_at_two_starts_of_the_bearers_turn_through_armour()
    {
        var s = new Scene().Foe("tank", 2, 0).Use("fire", 2, 0);
        Assert.Equal(97, s[1].Hp);
        Assert.Equal(92, s.End()[1].Hp);
        Assert.Equal(87, s.End()[1].Hp);
        Assert.Equal((87, 0), (s.End()[1].Hp, s.Stacks(s[1], "burn")));
    }

    [Fact]
    public void A_fourth_burn_replaces_the_weakest()
    {
        var s = new Scene(Small.Hero("mains mains mains mains")).Foe("post", 2, 0);
        for (var i = 0; i < 4; i++) s.Use("fire", 2, 0);
        Assert.Equal(3, s.Stacks(s[1], "burn"));
    }

    [Fact]
    public void Three_chills_take_a_turn_then_leave_the_bearer_immune_for_one_more()
    {
        var s = new Scene().At(-4, 0).Foe("walker", 1, 0).Use("frost", 1, 0);
        Assert.Equal(3, s.Stacks(s[1], "chill"));
        Assert.Equal((new Hex(1, 0), 0), (s.End()[1].Hex, s.Stacks(s[1], "chill")));
        Assert.Equal(0, s.Stacks(s.Use("frost", 1, 0)[1], "chill"));
        Assert.NotEqual(new Hex(1, 0), s.End()[1].Hex);
        Assert.Equal(3, s.Stacks(s.Use("frost", s[1].Hex.Q, s[1].Hex.R)[1], "chill"));
    }

    [Fact]
    public void A_trait_reaches_the_fight()
    {
        var s = new Scene().At(-4, 0).Foe(Small.Foe("walker") with { Traits = new[] { "trait.still" } }, 1, 0).Use("frost", 1, 0);
        Assert.Equal(2, s.Stacks(s[1], "chill"));
        Assert.NotEqual(new Hex(1, 0), s.End()[1].Hex);
        Assert.Equal(1, s.Stacks(s[1], "chill"));
    }

    [Fact]
    public void A_charge_adds_to_the_next_hit_that_is_not_storm_and_is_spent()
    {
        var s = new Scene(Small.Hero("mains mains mains")).Foe("post", 2, 0).Use("storm", 2, 0).Use("storm", 2, 0);
        Assert.Equal((80, 1), (s[1].Hp, s.Stacks(s[1], "spark")));
        s.Use("line", 2, 0);
        Assert.Equal((65, 0), (s[1].Hp, s.Stacks(s[1], "spark")));
    }

    [Fact]
    public void Staggered_lasts_through_the_bearers_next_turn_and_stops_its_answers()
    {
        var s = new Scene(Small.Hero("mains")).At(3, 0).Foe("thorn", 4, 0).Use("shove", 4, 0);
        Assert.Equal(1, s.Stacks(s[1], "stun"));
        var hp = s.Hero.Hp;
        Assert.Equal(hp, s.Use("hit", 4, 0).Hero.Hp);
        Assert.Equal(0, s.Stacks(s.End()[1], "stun"));
    }

    [Fact]
    public void Ward_absorbs_until_the_end_of_the_next_round_and_the_larger_one_stays()
    {
        var s = new Scene(Small.Hero("bulwark", red: 1)).At(-4, 0).Foe("post", 4, 0).Use("ward", -4, 0);
        Assert.Equal(20, s.Hero.Ward);
        Assert.Equal(20, s.End().Hero.Ward);
        Assert.Equal(0, s.End().Hero.Ward);
        var hit = new Scene().Foe("post", 1, 0).Use("ward", 0, 0).End();
        Assert.Equal((100, 10), (hit.Hero.Hp, hit.Hero.Ward));
    }

    [Fact]
    public void Healing_mends_the_wounded_body_and_never_raises_the_dead()
    {
        // Three bodies of 100 take 110 and are two, one of them hurt by 10. Of 30 more health it takes the 10.
        var s = new Scene().At(-4, 0).Troops(-2, 0).Foe("post", -1, 0, bodies: 11).End().End();
        Assert.Equal((190, 2), (s.Troop.Hp, s.Troop.Bodies));
        s.Use("mend", -2, 0);
        Assert.Equal((200, 2), (s.Troop.Hp, s.Troop.Bodies));
        Assert.Equal(100, new Scene().Foe("post", 4, 0).Use("mend", 0, 0).Hero.Hp);
    }

    [Fact]
    public void Mending_clears_what_is_bad_and_keeps_what_is_good()
    {
        var s = new Scene(Small.Hero("quick")).Foe("post", 4, 0).Ground("coal", (-1, 0)).Move(-1, 0).Use("ward", -1, 0).Use("mend", -1, 0);
        Assert.Equal((0, 20), (s.Stacks(s.Hero, "burn"), s.Hero.Ward));
    }

    [Fact]
    public void A_preview_says_when_a_ward_adds_nothing()
    {
        var giver = Small.Learned("post", "skill.ward", 3) with { Side = Side.Warband };
        var s = Battle.Start(Small.Rules, new BattleSetup(4, new Placed[] { new("hero", Small.Hero(), new(0, 0)), new("troops", giver, new(1, 0)) },
            new Placed[] { new("foe-1", Small.Foe("post"), new(-4, 0)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
        var ward = BattleCommand.Use("skill.ward", new(0, 0));
        ActorOutcome? Shown() => BattlePages.Preview(s, Battle.Apply(s, ward), ward).Outcomes.SingleOrDefault(o => o.Actor == "hero");
        Assert.Empty(Shown()!.Notes);

        // Three bodies give more than one: 60 against 20.
        s = Battle.Apply(Battle.Apply(Battle.Apply(s, BattleCommand.End).State, ward).State, BattleCommand.End).State;
        Assert.Equal(("hero", 60), (s.Current!.Name, s.Fighters[0].Ward));
        Assert.Equal(new[] { "no more ward" }, Shown()!.Notes);
        Assert.Equal(60, Battle.Apply(s, ward).State.Fighters[0].Ward);
    }

    [Fact]
    public void Nobody_of_the_other_side_heals_the_healthy()
    {
        var s = new Scene().At(-4, 0).Foe(Small.Learned("walker", "skill.mend"), 4, 0).End();
        Assert.DoesNotContain(s.Events, e => e is Acted { Skill: "skill.mend" });
        Assert.Contains(s.Events, e => e is Moved { Actor: "foe-1" });
    }
}
